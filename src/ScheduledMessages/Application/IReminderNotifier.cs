namespace ScheduledMessages.Application;

// Tells a user about a message they asked to be reminded of
public interface IReminderNotifier
{
    Task NotifyAsync(
        Guid userId, Guid channelId, Guid messageId, string channelName, string excerpt,
        CancellationToken cancellationToken = default);
}
