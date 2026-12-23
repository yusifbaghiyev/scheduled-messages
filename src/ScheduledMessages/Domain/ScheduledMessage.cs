namespace ScheduledMessages.Domain;

/// <summary>
/// A message its author asked to send later. It is not a channel message until the worker hands it to the ordinary
/// send, which checks membership at that moment. The row's id is the send's idempotency key, so a send that is tried
/// twice lands once. A sent row is deleted, a refused one stays as Failed.
/// </summary>
public sealed class ScheduledMessage : Entity
{
    public const int MaxContentLength = 4096;

    private ScheduledMessage()
    {
    }

    public ScheduledMessage(Guid channelId, Guid senderId, string content, Guid? replyToMessageId, DateTime scheduledForUtc)
    {
        if (content.Length > MaxContentLength)
        {
            throw new ArgumentException($"Message content cannot exceed {MaxContentLength} characters");
        }

        ChannelId = channelId;
        SenderId = senderId;
        Content = content;
        ReplyToMessageId = replyToMessageId;
        ScheduledForUtc = scheduledForUtc;
        Status = ScheduledMessageStatus.Pending;
    }

    public Guid ChannelId { get; private set; }

    public Guid SenderId { get; private set; }

    public string Content { get; private set; } = string.Empty;

    public Guid? ReplyToMessageId { get; private set; }

    public DateTime ScheduledForUtc { get; private set; }

    // Sending and Failed are written by the worker's SQL, never through this class
    public ScheduledMessageStatus Status { get; private set; }

    public DateTime? ClaimedAtUtc { get; private set; }

    public string? FailureCode { get; private set; }

    // The quoted message is gone: the message goes out without the quote
    public void DropReplyTarget()
    {
        ReplyToMessageId = null;
        UpdateTimestamp();
    }

    /// <summary>
    /// Edits a waiting or failed message. Editing is also how the author retries a failed one.
    /// A message that is being sent cannot change under the worker.
    /// </summary>
    public bool TryReschedule(string content, DateTime scheduledForUtc)
    {
        if (Status == ScheduledMessageStatus.Sending)
        {
            return false;
        }

        if (content.Length > MaxContentLength)
        {
            throw new ArgumentException($"Message content cannot exceed {MaxContentLength} characters");
        }

        Content = content;
        ScheduledForUtc = scheduledForUtc;
        Status = ScheduledMessageStatus.Pending;
        ClaimedAtUtc = null;
        FailureCode = null;
        UpdateTimestamp();
        return true;
    }
}
