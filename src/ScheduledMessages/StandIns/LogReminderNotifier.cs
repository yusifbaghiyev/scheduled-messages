using Microsoft.Extensions.Logging;
using ScheduledMessages.Application;

namespace ScheduledMessages.StandIns;

// The full system stores a notification and pushes it to the user's devices. Here it is one log line
public sealed class LogReminderNotifier(ILogger<LogReminderNotifier> logger) : IReminderNotifier
{
    public Task NotifyAsync(
        Guid userId, Guid channelId, Guid messageId, string channelName, string excerpt,
        CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "Reminder for user {UserId} about message {MessageId} in {ChannelName}: {Excerpt}",
            userId, messageId, channelName, excerpt);
        return Task.CompletedTask;
    }
}
