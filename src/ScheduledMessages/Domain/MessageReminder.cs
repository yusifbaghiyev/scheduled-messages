namespace ScheduledMessages.Domain;

/// <summary>
/// "Remind me about this message": one per user per message. The worker turns it into a notification at its time
/// and deletes it. A deleted message or a channel the user has left ends it without a word.
/// </summary>
public sealed class MessageReminder : Entity
{
    private MessageReminder()
    {
    }

    public MessageReminder(Guid userId, Guid channelId, Guid messageId, DateTime remindAtUtc)
    {
        UserId = userId;
        ChannelId = channelId;
        MessageId = messageId;
        RemindAtUtc = remindAtUtc;
    }

    public Guid UserId { get; private set; }

    public Guid ChannelId { get; private set; }

    public Guid MessageId { get; private set; }

    public DateTime RemindAtUtc { get; private set; }

    public DateTime? ClaimedAtUtc { get; private set; }
}
