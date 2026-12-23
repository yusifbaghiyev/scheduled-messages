using Microsoft.Extensions.DependencyInjection;
using ScheduledMessages.Application;
using ScheduledMessages.Domain;

namespace ScheduledMessages.Tests;

public class SendingDueMessagesTests(PostgresFixture postgres) : SchedulingTestBase(postgres)
{
    [Fact]
    public async Task A_message_goes_out_at_its_time_and_its_row_is_deleted()
    {
        var id = await Scheduled("Stand-up moves to 10:00", Minutes(10));

        Clock.Advance(Minutes(9));
        await Worker().SendDueMessagesAsync();
        Assert.Empty(await Sent());

        Clock.Advance(Minutes(1));
        await Worker().SendDueMessagesAsync();

        var message = Assert.Single(await Sent());
        Assert.Equal("Stand-up moves to 10:00", message.Content);
        Assert.Equal(id, message.ClientMessageId);
        Assert.Null(await Find(id));
    }

    [Fact]
    public async Task A_refused_send_leaves_the_row_failed_with_the_reason()
    {
        var id = await Scheduled("Stand-up moves to 10:00", Minutes(10));
        await LeaveChannel(Author);
        Clock.Advance(Minutes(10));

        await Worker().SendDueMessagesAsync();

        var row = await Find(id);
        Assert.Equal(ScheduledMessageStatus.Failed, row!.Status);
        Assert.Equal("MustBeMemberToSendMessages", row.FailureCode);
        Assert.Null(row.ClaimedAtUtc);
        Assert.Empty(await Sent());
    }

    [Fact]
    public async Task A_failed_message_is_not_tried_again_by_itself()
    {
        await Scheduled("Stand-up moves to 10:00", Minutes(10));
        await LeaveChannel(Author);
        Clock.Advance(Minutes(10));
        await Worker().SendDueMessagesAsync();

        Clock.Advance(Minutes(30));
        await Worker().SendDueMessagesAsync();

        Assert.Single(Sends.Calls);
    }

    [Fact]
    public async Task A_message_whose_quoted_message_is_gone_goes_out_without_the_quote()
    {
        await Scheduled("Agreed, shipping on Friday", Minutes(10), replyTo: ReadersMessage);
        await DeleteMessage(ReadersMessage);
        Clock.Advance(Minutes(10));

        await Worker().SendDueMessagesAsync();

        Assert.Null(Assert.Single(await Sent()).ReplyToMessageId);
    }

    [Fact]
    public async Task A_quoted_message_that_is_still_there_stays_quoted()
    {
        await Scheduled("Agreed, shipping on Friday", Minutes(10), replyTo: ReadersMessage);
        Clock.Advance(Minutes(10));

        await Worker().SendDueMessagesAsync();

        Assert.Equal(ReadersMessage, Assert.Single(await Sent()).ReplyToMessageId);
    }

    [Fact]
    public async Task A_row_claimed_by_one_sweep_cannot_be_claimed_by_another()
    {
        var id = await Scheduled("Stand-up moves to 10:00", Minutes(10));
        Clock.Advance(Minutes(10));

        var first = await Claim(id);
        var second = await Claim(id);

        Assert.Equal(ScheduledMessageStatus.Sending, first!.Status);
        Assert.Equal(Clock.UtcNow, first.ClaimedAtUtc);
        Assert.Null(second);
    }

    [Fact]
    public async Task Two_workers_never_send_the_same_message()
    {
        await Scheduled("first", Minutes(1));
        await Scheduled("second", Minutes(2));
        Clock.Advance(Minutes(2));
        var first = Sends.Hold("first");
        var second = Sends.Hold("second");

        // Worker A lists both rows, takes the first and stops in its send
        var workerA = Worker().SendDueMessagesAsync();
        await first.Reached;

        // Worker B finds only the second row free, takes it and stops in its send
        var workerB = Worker().SendDueMessagesAsync();
        await second.Reached;

        // Worker A goes on to the second row of its list, which worker B is still sending
        first.Release();
        await workerA;
        second.Release();
        await workerB;

        Assert.Equal(["first", "second"], Sends.Calls.Order());
        Assert.Equal(["first", "second"], (await Sent()).Select(m => m.Content));
    }

    [Fact]
    public async Task A_claim_left_by_a_dead_worker_is_taken_again_after_five_minutes()
    {
        var id = await Scheduled("Deploy starts at noon", Minutes(10));
        Clock.Advance(Minutes(10));
        await Claim(id);

        Clock.Advance(MessageScheduling.StaleClaimAfter);
        await Worker().SendDueMessagesAsync();
        Assert.Empty(await Sent());

        Clock.Advance(TimeSpan.FromSeconds(1));
        await Worker().SendDueMessagesAsync();

        Assert.Single(await Sent());
        Assert.Null(await Find(id));
    }

    [Fact]
    public async Task A_send_that_landed_before_the_worker_died_is_not_stored_twice()
    {
        var id = await Scheduled("Deploy starts at noon", Minutes(10));
        Clock.Advance(Minutes(10));
        var row = await Claim(id);

        // The message went out, and the process died before it could delete the row
        await Run(services => services.GetRequiredService<IMessageSender>()
            .SendAsync(row!.ChannelId, row.SenderId, row.Content, row.ReplyToMessageId, clientMessageId: row.Id));

        Clock.Advance(Minutes(6));
        await Worker().SendDueMessagesAsync();

        Assert.Equal(2, Sends.Calls.Count);
        Assert.Single(await Sent());
        Assert.Null(await Find(id));
    }

    [Fact]
    public async Task A_worker_whose_claim_was_taken_over_cannot_mark_the_row_failed()
    {
        var id = await Scheduled("Deploy starts at noon", Minutes(10));
        Clock.Advance(Minutes(10));

        // Worker A hangs in its send for so long that worker B takes the row over
        var hungA = Sends.Hold("Deploy starts at noon");
        var workerA = Worker().SendDueMessagesAsync();
        await hungA.Reached;
        Clock.Advance(Minutes(6));
        var heldB = Sends.Hold("Deploy starts at noon");
        var workerB = Worker().SendDueMessagesAsync();
        await heldB.Reached;

        // Worker A wakes up to a refusal. The row is worker B's by now, so A's verdict is not written
        await LeaveChannel(Author);
        hungA.Release();
        await workerA;
        var row = await Find(id);
        Assert.Equal(ScheduledMessageStatus.Sending, row!.Status);
        Assert.Equal(Clock.UtcNow, row.ClaimedAtUtc);

        heldB.Release();
        await workerB;
        Assert.Equal(ScheduledMessageStatus.Failed, (await Find(id))!.Status);
    }

    [Fact]
    public async Task A_send_that_keeps_throwing_is_tried_again_and_given_up_an_hour_after_its_time()
    {
        var id = await Scheduled("Deploy starts at noon", Minutes(10));
        Sends.Fails = _ => true;
        Clock.Advance(Minutes(10));

        // The first try throws. The row keeps its claim, so nothing touches it for five minutes
        await Worker().SendDueMessagesAsync();
        Clock.Advance(Minutes(2));
        await Worker().SendDueMessagesAsync();
        Assert.Single(Sends.Calls);
        Assert.Equal(ScheduledMessageStatus.Sending, (await Find(id))!.Status);

        // Six minutes after its time: tried again, not given up yet
        Clock.Advance(Minutes(4));
        await Worker().SendDueMessagesAsync();
        Assert.Equal(2, Sends.Calls.Count);
        Assert.Equal(ScheduledMessageStatus.Sending, (await Find(id))!.Status);

        // Sixty-one minutes after its time: the last try
        Clock.Advance(Minutes(55));
        await Worker().SendDueMessagesAsync();

        var row = await Find(id);
        Assert.Equal(ScheduledMessageStatus.Failed, row!.Status);
        Assert.Equal("SendFailed", row.FailureCode);
        Assert.Empty(await Sent());
    }

    [Fact]
    public async Task One_message_that_throws_does_not_hold_up_the_rest_of_the_batch()
    {
        var broken = await Scheduled("broken", Minutes(1));
        await Scheduled("fine", Minutes(2));
        Sends.Fails = content => content == "broken";
        Clock.Advance(Minutes(2));

        await Worker().SendDueMessagesAsync();

        Assert.Equal("fine", Assert.Single(await Sent()).Content);
        Assert.Equal(ScheduledMessageStatus.Sending, (await Find(broken))!.Status);
    }

    [Fact]
    public async Task A_message_edited_while_the_batch_runs_goes_out_with_its_new_text()
    {
        await Scheduled("first in the batch", Minutes(1));
        var edited = await Scheduled("old text", Minutes(2));
        Clock.Advance(Minutes(2));

        // The sweep has listed both rows and is busy with the first one
        var held = Sends.Hold("first in the batch");
        var sweep = Worker().SendDueMessagesAsync();
        await held.Reached;

        // The author edits the second row, and the batch is slow enough for the new time to pass as well
        Assert.True((await Reschedule(edited, "new text", Minutes(1))).IsSuccess);
        Clock.Advance(Minutes(1));
        held.Release();
        await sweep;

        Assert.Equal(["first in the batch", "new text"], (await Sent()).Select(m => m.Content));
    }

    [Fact]
    public async Task A_message_moved_to_a_later_time_while_the_batch_runs_is_not_sent()
    {
        await Scheduled("first in the batch", Minutes(1));
        var moved = await Scheduled("moved", Minutes(2));
        Clock.Advance(Minutes(2));
        var held = Sends.Hold("first in the batch");
        var sweep = Worker().SendDueMessagesAsync();
        await held.Reached;

        Assert.True((await Reschedule(moved, "moved", Minutes(30))).IsSuccess);
        held.Release();
        await sweep;

        Assert.Equal("first in the batch", Assert.Single(await Sent()).Content);
        Assert.Equal(ScheduledMessageStatus.Pending, (await Find(moved))!.Status);
    }

    [Fact]
    public async Task A_message_cancelled_while_the_batch_runs_is_not_sent()
    {
        await Scheduled("first in the batch", Minutes(1));
        var cancelled = await Scheduled("cancelled", Minutes(2));
        Clock.Advance(Minutes(2));
        var held = Sends.Hold("first in the batch");
        var sweep = Worker().SendDueMessagesAsync();
        await held.Reached;

        Assert.True((await Cancel(cancelled)).IsSuccess);
        held.Release();
        await sweep;

        Assert.Equal("first in the batch", Assert.Single(await Sent()).Content);
    }

    [Fact]
    public async Task A_refusal_is_recorded_when_the_clock_is_finer_than_the_database()
    {
        var id = await Scheduled("Stand-up moves to 10:00", Minutes(10));
        await LeaveChannel(Author);

        // PostgreSQL keeps microseconds and a .NET tick is a tenth of one. The claim time is compared after
        // a round trip through the database, and must still match
        Clock.Advance(Minutes(10) + TimeSpan.FromTicks(7));
        await Worker().SendDueMessagesAsync();

        Assert.Equal(ScheduledMessageStatus.Failed, (await Find(id))!.Status);
    }
}
