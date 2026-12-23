namespace ScheduledMessages.Application;

/// <summary>A message waiting to be sent, or one that failed, as its author sees it.</summary>
public sealed record ScheduledMessageDto(
    Guid Id,
    Guid ChannelId,
    string Content,
    Guid? ReplyToMessageId,
    DateTime ScheduledForUtc,
    string Status,
    string? FailureCode);

public sealed record MessageReminderDto(Guid MessageId, DateTime RemindAtUtc);

// Both lists the chat needs when it opens, in one request
public sealed record SchedulingStateDto(List<ScheduledMessageDto> ScheduledMessages, List<MessageReminderDto> Reminders);
