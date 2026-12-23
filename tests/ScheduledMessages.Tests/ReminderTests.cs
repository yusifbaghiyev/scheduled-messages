using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ScheduledMessages.Application;
using ScheduledMessages.Domain;
using ScheduledMessages.StandIns;

namespace ScheduledMessages.Tests;

public class ReminderTests(PostgresFixture postgres) : SchedulingTestBase(postgres)
{
    private Task<List<MessageReminder>> Reminders() =>
        Run(services => services.GetRequiredService<Persistence.SchedulingDbContext>().MessageReminders
            .AsNoTracking().OrderBy(r => r.RemindAtUtc).ToListAsync());

    private Task<bool> ClaimReminder(Guid id) =>
        Run(services => services.GetRequiredService<ISchedulingRepository>().TryClaimReminderAsync(
            id, Clock.UtcNow, Clock.UtcNow - MessageScheduling.StaleClaimAfter));

    [Fact]
    public async Task Setting_a_reminder_again_moves_it()
    {
        Assert.True((await SetReminder(Minutes(10))).IsSuccess);
        Assert.True((await SetReminder(Minutes(45))).IsSuccess);

        var reminder = Assert.Single((await State()).Reminders);
        Assert.Equal(ReadersMessage, reminder.MessageId);
        Assert.Equal(Clock.UtcNow + Minutes(45), reminder.RemindAtUtc);
    }

    [Fact]
    public async Task Two_people_can_each_have_a_reminder_on_the_same_message()
    {
        await SetReminder(Minutes(10), user: Author);
        await SetReminder(Minutes(20), user: Reader);

        Assert.Equal(Clock.UtcNow + Minutes(10), Assert.Single((await State(Author)).Reminders).RemindAtUtc);
        Assert.Equal(Clock.UtcNow + Minutes(20), Assert.Single((await State(Reader)).Reminders).RemindAtUtc);
    }

    [Fact]
    public async Task A_reminder_needs_a_live_message_of_a_channel_the_caller_is_in()
    {
        Assert.Equal("MessageNotFound", (await SetReminder(Minutes(10), message: Guid.NewGuid())).Code);
        Assert.Equal("NotChannelMember", (await SetReminder(Minutes(10), user: Outsider)).Code);
        Assert.Equal("ReminderTimeOutOfRange", (await SetReminder(TimeSpan.FromSeconds(30))).Code);

        await DeleteMessage(ReadersMessage);
        Assert.Equal("CannotRemindDeletedMessage", (await SetReminder(Minutes(10))).Code);
    }

    [Fact]
    public async Task The_cap_counts_new_reminders_and_moving_an_old_one_is_always_allowed()
    {
        var another = Guid.NewGuid();
        await Db(async context =>
        {
            context.Messages.Add(new Message
            {
                Id = another,
                ChannelId = ChannelId,
                SenderId = Reader,
                Content = "One more thing",
                ClientMessageId = another,
            });
            context.MessageReminders.AddRange(Enumerable.Range(1, MessageScheduling.MaxPendingRemindersPerUser - 1)
                .Select(_ => new MessageReminder(Author, ChannelId, Guid.NewGuid(), Clock.UtcNow.AddHours(1))));
            await context.SaveChangesAsync();
        });
        Assert.True((await SetReminder(Minutes(10))).IsSuccess);

        Assert.Equal("TooManyReminders", (await SetReminder(Minutes(10), message: another)).Code);
        Assert.True((await SetReminder(Minutes(20))).IsSuccess);
    }

    [Fact]
    public async Task A_due_reminder_fires_once_and_is_removed()
    {
        await SetReminder(Minutes(10));

        Clock.Advance(Minutes(9));
        await Worker().FireDueRemindersAsync();
        Assert.Empty(Notifier.Sent);

        Clock.Advance(Minutes(1));
        await Worker().FireDueRemindersAsync();
        await Worker().FireDueRemindersAsync();

        Assert.Equal(
            new Notification(Author, ReadersMessage, "release-planning", "The release notes are ready for review."),
            Assert.Single(Notifier.Sent));
        Assert.Empty(await Reminders());
    }

    [Fact]
    public async Task A_reminder_set_again_while_it_fires_survives()
    {
        await SetReminder(Minutes(10));
        Clock.Advance(Minutes(10));

        // The notification is out, and before the worker removes the row the user asks to be reminded once more
        Notifier.AfterNotify = () => SetReminder(Minutes(30));
        await Worker().FireDueRemindersAsync();

        var kept = Assert.Single(await Reminders());
        Assert.Equal(Clock.UtcNow + Minutes(30), kept.RemindAtUtc);
        Assert.Null(kept.ClaimedAtUtc);

        Clock.Advance(Minutes(30));
        await Worker().FireDueRemindersAsync();

        Assert.Equal(2, Notifier.Sent.Count);
        Assert.Empty(await Reminders());
    }

    [Fact]
    public async Task A_reminder_about_a_deleted_message_ends_without_a_word()
    {
        await SetReminder(Minutes(10));
        await DeleteMessage(ReadersMessage);
        Clock.Advance(Minutes(10));

        await Worker().FireDueRemindersAsync();

        Assert.Empty(Notifier.Sent);
        Assert.Empty(await Reminders());
    }

    [Fact]
    public async Task A_reminder_for_someone_who_left_the_channel_ends_without_a_word()
    {
        await SetReminder(Minutes(10));
        await LeaveChannel(Author);
        Clock.Advance(Minutes(10));

        await Worker().FireDueRemindersAsync();

        Assert.Empty(Notifier.Sent);
        Assert.Empty(await Reminders());
    }

    [Fact]
    public async Task A_cleared_reminder_never_fires_and_clearing_twice_is_fine()
    {
        await SetReminder(Minutes(10));
        var clear = new RemoveMessageReminderCommand(ReadersMessage, Author);

        Assert.True((await Run(services => services.GetRequiredService<RemoveMessageReminderCommandHandler>().Handle(clear))).IsSuccess);
        Assert.True((await Run(services => services.GetRequiredService<RemoveMessageReminderCommandHandler>().Handle(clear))).IsSuccess);
        Clock.Advance(Minutes(10));
        await Worker().FireDueRemindersAsync();

        Assert.Empty(Notifier.Sent);
    }

    [Fact]
    public async Task A_reminder_claimed_by_one_sweep_cannot_be_claimed_by_another()
    {
        await SetReminder(Minutes(10));
        Clock.Advance(Minutes(10));
        var id = Assert.Single(await Reminders()).Id;

        Assert.True(await ClaimReminder(id));
        Assert.False(await ClaimReminder(id));
    }

    [Fact]
    public async Task A_reminder_whose_worker_died_fires_after_five_minutes()
    {
        await SetReminder(Minutes(10));
        Clock.Advance(Minutes(10));
        await ClaimReminder(Assert.Single(await Reminders()).Id);

        Clock.Advance(MessageScheduling.StaleClaimAfter);
        await Worker().FireDueRemindersAsync();
        Assert.Empty(Notifier.Sent);

        Clock.Advance(TimeSpan.FromSeconds(1));
        await Worker().FireDueRemindersAsync();

        Assert.Single(Notifier.Sent);
        Assert.Empty(await Reminders());
    }

    [Fact]
    public async Task A_reminder_that_keeps_failing_is_dropped_an_hour_after_its_time()
    {
        await SetReminder(Minutes(10));
        Notifier.Fails = true;
        Clock.Advance(Minutes(10));

        await Worker().FireDueRemindersAsync();
        Assert.NotNull(Assert.Single(await Reminders()).ClaimedAtUtc);

        Clock.Advance(Minutes(61));
        await Worker().FireDueRemindersAsync();

        Assert.Empty(await Reminders());
        Assert.Empty(Notifier.Sent);
    }

    [Fact]
    public async Task A_fired_reminder_is_removed_when_the_clock_is_finer_than_the_database()
    {
        await SetReminder(Minutes(10));

        // The same check as for scheduled messages: the claim time has a fraction PostgreSQL does not keep
        Clock.Advance(Minutes(10) + TimeSpan.FromTicks(7));
        await Worker().FireDueRemindersAsync();

        Assert.Single(Notifier.Sent);
        Assert.Empty(await Reminders());
    }
}
