namespace ScheduledMessages.Application;

/// <summary>
/// The ordinary send of the messaging system, the one the Send button uses. It judges membership at the moment of
/// the call. clientMessageId is the idempotency key: a second call with the same id stores nothing new and answers
/// as the first one did.
/// </summary>
public interface IMessageSender
{
    Task<Result> SendAsync(
        Guid channelId, Guid senderId, string content, Guid? replyToMessageId, Guid clientMessageId,
        CancellationToken cancellationToken = default);
}
