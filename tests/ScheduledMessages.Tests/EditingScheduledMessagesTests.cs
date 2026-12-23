using ScheduledMessages.Domain;

namespace ScheduledMessages.Tests;

public class EditingScheduledMessagesTests(PostgresFixture postgres) : SchedulingTestBase(postgres)
{
    [Fact]
    public async Task Only_a_member_of_the_channel_can_schedule_a_message()
    {
        var result = await Schedule("Hello", Minutes(10), sender: Outsider);

        Assert.Equal("MustBeMemberToSendMessages", result.Code);
    }

    [Fact]
    public async Task The_time_must_be_at_least_a_minute_ahead_and_within_a_year()
    {
        Assert.Equal("ScheduleTimeOutOfRange", (await Schedule("Hello", TimeSpan.FromSeconds(59))).Code);
        Assert.Equal("ScheduleTimeOutOfRange", (await Schedule("Hello", TimeSpan.FromDays(366))).Code);
        Assert.True((await Schedule("Hello", Minutes(1))).IsSuccess);
    }

    [Fact]
    public async Task A_message_without_text_or_over_the_limit_is_refused()
    {
        Assert.Equal("EmptyMessage", (await Schedule("   ", Minutes(10))).Code);
        Assert.Equal("MessageTooLong", (await Schedule(new string('a', 4097), Minutes(10))).Code);
    }

    [Fact]
    public async Task A_reply_must_quote_a_message_of_the_same_channel()
    {
        var result = await Schedule("Agreed", Minutes(10), replyTo: Guid.NewGuid());

        Assert.Equal("ReplyTargetNotInChannel", result.Code);
    }

    [Fact]
    public async Task A_user_holds_at_most_a_hundred_scheduled_messages()
    {
        await Db(async context =>
        {
            context.ScheduledMessages.AddRange(Enumerable.Range(0, MessageScheduling.MaxPendingMessagesPerUser)
                .Select(i => new ScheduledMessage(ChannelId, Author, $"Message {i}", null, Clock.UtcNow.AddHours(1))));
            await context.SaveChangesAsync();
        });

        Assert.Equal("TooManyScheduledMessages", (await Schedule("One more", Minutes(10))).Code);
        Assert.True((await Schedule("Somebody else's", Minutes(10), sender: Reader)).IsSuccess);
    }

    [Fact]
    public async Task The_list_shows_the_callers_own_messages_soonest_first()
    {
        await Scheduled("later", Minutes(30));
        await Scheduled("sooner", Minutes(10));
        await Schedule("somebody else's", Minutes(5), sender: Reader);

        var state = await State();

        Assert.Equal(["sooner", "later"], state.ScheduledMessages.Select(m => m.Content));
        Assert.All(state.ScheduledMessages, m => Assert.Equal("Pending", m.Status));
    }

    [Fact]
    public async Task Editing_changes_the_text_and_the_time()
    {
        var id = await Scheduled("Stand-up moves to 10:00", Minutes(10));

        Assert.True((await Reschedule(id, "Stand-up moves to 11:00", Minutes(70))).IsSuccess);

        var row = await Find(id);
        Assert.Equal("Stand-up moves to 11:00", row!.Content);
        Assert.Equal(Clock.UtcNow + Minutes(70), row.ScheduledForUtc);
    }

    [Fact]
    public async Task Somebody_elses_message_answers_like_a_missing_one()
    {
        var id = await Scheduled("Stand-up moves to 10:00", Minutes(10));

        Assert.Equal("ScheduledMessageNotFound", (await Reschedule(id, "Changed", Minutes(20), sender: Reader)).Code);
        Assert.Equal("ScheduledMessageNotFound", (await Cancel(id, sender: Reader)).Code);
        Assert.Equal("ScheduledMessageNotFound", (await Cancel(Guid.NewGuid())).Code);
        Assert.Equal("Stand-up moves to 10:00", (await Find(id))!.Content);
    }

    [Fact]
    public async Task A_cancelled_message_is_gone_and_is_never_sent()
    {
        var id = await Scheduled("Stand-up moves to 10:00", Minutes(10));

        Assert.True((await Cancel(id)).IsSuccess);
        Clock.Advance(Minutes(10));
        await Worker().SendDueMessagesAsync();

        Assert.Null(await Find(id));
        Assert.Empty(await Sent());
    }

    [Fact]
    public async Task A_message_that_is_being_sent_can_be_neither_edited_nor_cancelled()
    {
        var id = await Scheduled("Stand-up moves to 10:00", Minutes(10));
        Clock.Advance(Minutes(10));
        await Claim(id);

        Assert.Equal("ScheduledMessageBeingSent", (await Reschedule(id, "Too late", Minutes(10))).Code);
        Assert.Equal("ScheduledMessageBeingSent", (await Cancel(id)).Code);
        Assert.Equal("Stand-up moves to 10:00", (await Find(id))!.Content);
    }

    [Fact]
    public async Task An_edit_that_loses_the_race_with_the_worker_is_refused_and_the_old_text_goes_out()
    {
        var id = await Scheduled("old text", Minutes(10));
        Clock.Advance(Minutes(10));

        // The edit has read the row as waiting. Before it saves, the worker takes the row and starts the send
        var held = Sends.Hold("old text");
        var sweep = Task.CompletedTask;
        BeforeSave.Once = async () =>
        {
            sweep = Worker().SendDueMessagesAsync();
            await held.Reached;
        };

        var result = await Reschedule(id, "new text", Minutes(10));
        held.Release();
        await sweep;

        Assert.Equal("ScheduledMessageBeingSent", result.Code);
        Assert.Equal("old text", Assert.Single(await Sent()).Content);
        Assert.Null(await Find(id));
    }

    [Fact]
    public async Task A_failed_message_is_retried_by_editing_it()
    {
        var id = await Scheduled("Stand-up moves to 10:00", Minutes(10));
        await LeaveChannel(Author);
        Clock.Advance(Minutes(10));
        await Worker().SendDueMessagesAsync();
        Assert.Equal("Failed", Assert.Single((await State()).ScheduledMessages).Status);

        await Db(async context =>
        {
            context.ChannelMembers.Add(new StandIns.ChannelMember { ChannelId = ChannelId, UserId = Author });
            await context.SaveChangesAsync();
        });
        Assert.True((await Reschedule(id, "Stand-up moves to 10:00", Minutes(5))).IsSuccess);

        var waiting = Assert.Single((await State()).ScheduledMessages);
        Assert.Equal("Pending", waiting.Status);
        Assert.Null(waiting.FailureCode);

        Clock.Advance(Minutes(5));
        await Worker().SendDueMessagesAsync();

        Assert.Single(await Sent());
    }

    [Fact]
    public async Task Editing_drops_a_quote_whose_message_is_gone()
    {
        var id = await Scheduled("Agreed, shipping on Friday", Minutes(10), replyTo: ReadersMessage);
        await DeleteMessage(ReadersMessage);

        Assert.True((await Reschedule(id, "Agreed, shipping on Friday", Minutes(20))).IsSuccess);

        Assert.Null((await Find(id))!.ReplyToMessageId);
    }
}
