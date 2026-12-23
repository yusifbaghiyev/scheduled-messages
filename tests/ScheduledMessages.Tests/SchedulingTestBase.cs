using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ScheduledMessages.Application;
using ScheduledMessages.Domain;
using ScheduledMessages.Persistence;
using ScheduledMessages.StandIns;
using ScheduledMessages.Worker;

namespace ScheduledMessages.Tests;

/// <summary>
/// Every database test starts with empty tables, one channel with two members (the author and a reader) and one
/// message from the reader. The clock, the sender and the notifier are in the test's hands.
/// </summary>
[Collection(PostgresCollection.Name)]
public abstract class SchedulingTestBase(PostgresFixture postgres) : IAsyncLifetime
{
    private ServiceProvider _services = null!;

    protected Guid ChannelId { get; } = Guid.NewGuid();

    protected Guid Author { get; } = Guid.NewGuid();

    protected Guid Reader { get; } = Guid.NewGuid();

    protected Guid Outsider { get; } = Guid.NewGuid();

    protected Guid ReadersMessage { get; } = Guid.NewGuid();

    private protected TestClock Clock { get; } = new();

    private protected SendProbe Sends { get; } = new();

    private protected RecordingNotifier Notifier { get; } = new();

    private protected BeforeSave BeforeSave { get; } = new();

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddScheduledMessages(postgres.ConnectionString);
        services.ConfigureDbContext<SchedulingDbContext>(options => options.AddInterceptors(BeforeSave));
        services.AddScoped<TableMessageSender>();
        services.AddScoped<IMessageSender>(sp => new ProbedSender(sp.GetRequiredService<TableMessageSender>(), Sends));
        services.AddSingleton<IReminderNotifier>(Notifier);
        _services = services.BuildServiceProvider();

        await Db(async context =>
        {
            await context.Database.ExecuteSqlRawAsync(
                "TRUNCATE scheduled_messages, message_reminders, messages, channel_members, channels");
            context.Channels.Add(new Channel { Id = ChannelId, Name = "release-planning" });
            context.ChannelMembers.AddRange(
                new ChannelMember { ChannelId = ChannelId, UserId = Author },
                new ChannelMember { ChannelId = ChannelId, UserId = Reader });
            context.Messages.Add(new Message
            {
                Id = ReadersMessage,
                ChannelId = ChannelId,
                SenderId = Reader,
                Content = "The release notes are ready for review.",
                ClientMessageId = ReadersMessage,
                CreatedAtUtc = Clock.UtcNow,
            });
            await context.SaveChangesAsync();
        });
    }

    public async Task DisposeAsync() => await _services.DisposeAsync();

    protected static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

    // Each call gets its own scope, as each request and each sweep does
    protected async Task<T> Run<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    protected Task Db(Func<SchedulingDbContext, Task> action) =>
        Run(async services =>
        {
            await action(services.GetRequiredService<SchedulingDbContext>());
            return true;
        });

    protected SchedulingWorker Worker() => new(_services, Clock, NullLogger<SchedulingWorker>.Instance);

    protected Task<Result<Guid>> Schedule(string content, TimeSpan fromNow, Guid? sender = null, Guid? replyTo = null) =>
        Run(services => services.GetRequiredService<ScheduleMessageCommandHandler>().Handle(
            new ScheduleMessageCommand(ChannelId, sender ?? Author, content, replyTo, Clock.UtcNow + fromNow)));

    protected async Task<Guid> Scheduled(string content, TimeSpan fromNow, Guid? replyTo = null)
    {
        var result = await Schedule(content, fromNow, replyTo: replyTo);
        Assert.True(result.IsSuccess, result.Error);
        return result.Value;
    }

    protected Task<Result> Reschedule(Guid id, string content, TimeSpan fromNow, Guid? sender = null) =>
        Run(services => services.GetRequiredService<RescheduleMessageCommandHandler>().Handle(
            new RescheduleMessageCommand(id, ChannelId, sender ?? Author, content, Clock.UtcNow + fromNow)));

    protected Task<Result> Cancel(Guid id, Guid? sender = null) =>
        Run(services => services.GetRequiredService<CancelScheduledMessageCommandHandler>().Handle(
            new CancelScheduledMessageCommand(id, ChannelId, sender ?? Author)));

    protected Task<Result> SetReminder(TimeSpan fromNow, Guid? user = null, Guid? message = null) =>
        Run(services => services.GetRequiredService<SetMessageReminderCommandHandler>().Handle(
            new SetMessageReminderCommand(ChannelId, message ?? ReadersMessage, user ?? Author, Clock.UtcNow + fromNow)));

    protected async Task<SchedulingStateDto> State(Guid? user = null) =>
        (await Run(services => services.GetRequiredService<GetSchedulingStateQueryHandler>().Handle(
            new GetSchedulingStateQuery(ChannelId, user ?? Author)))).Value!;

    // What a worker does first: it takes the row. A test that stops here has a worker that died in the middle
    protected Task<ScheduledMessage?> Claim(Guid id) =>
        Run(services => services.GetRequiredService<ISchedulingRepository>().ClaimScheduledAsync(
            id, Clock.UtcNow, Clock.UtcNow - MessageScheduling.StaleClaimAfter));

    protected Task<ScheduledMessage?> Find(Guid id) =>
        Run(services => services.GetRequiredService<SchedulingDbContext>().ScheduledMessages
            .AsNoTracking().FirstOrDefaultAsync(m => m.Id == id));

    // The texts the channel has received from the author, in the order of the alphabet
    protected Task<List<Message>> Sent() =>
        Run(services => services.GetRequiredService<SchedulingDbContext>().Messages
            .AsNoTracking().Where(m => m.SenderId == Author).OrderBy(m => m.Content).ToListAsync());

    protected Task LeaveChannel(Guid userId) =>
        Db(context => context.ChannelMembers.Where(m => m.UserId == userId).ExecuteDeleteAsync());

    protected Task DeleteMessage(Guid messageId) =>
        Db(context => context.Messages.Where(m => m.Id == messageId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsDeleted, true)));
}
