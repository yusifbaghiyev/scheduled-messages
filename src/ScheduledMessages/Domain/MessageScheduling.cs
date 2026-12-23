namespace ScheduledMessages.Domain;

/// <summary>The limits of scheduled messages and reminders, kept in one place.</summary>
public static class MessageScheduling
{
    // The worker looks every 30 seconds, so anything closer than this is "send now" with extra steps
    public static readonly TimeSpan MinLead = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan MaxLead = TimeSpan.FromDays(365);

    // Failed messages count too: they are still the author's to retry or delete
    public const int MaxPendingMessagesPerUser = 100;

    public const int MaxPendingRemindersPerUser = 200;

    // A claim older than this is taken again, because its process died in the middle of the send.
    // Sending again is safe: the send carries the row's id, and a send that did land is not stored twice
    public static readonly TimeSpan StaleClaimAfter = TimeSpan.FromMinutes(5);

    // A row whose send keeps throwing is tried again after every StaleClaimAfter, until it is this far past
    // its time. Then a scheduled message is marked failed and a reminder is dropped
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(1);

    public const int ReminderExcerptLength = 120;

    public static bool IsWithinWindow(DateTime whenUtc, DateTime nowUtc) =>
        whenUtc >= nowUtc + MinLead && whenUtc <= nowUtc + MaxLead;

    /// <summary>The start of a message, as a reminder shows it.</summary>
    public static string ReminderExcerpt(string content)
    {
        if (content.Length <= ReminderExcerptLength)
        {
            return content;
        }

        // An emoji is two chars. A cut between them leaves half a character, which PostgreSQL refuses to store
        var cut = char.IsHighSurrogate(content[ReminderExcerptLength - 1]) ? ReminderExcerptLength - 1 : ReminderExcerptLength;
        return content[..cut].TrimEnd() + "\u2026";
    }
}

/// <summary>Where a scheduled message is in its life. A message that was sent is deleted.</summary>
public enum ScheduledMessageStatus
{
    Pending = 0,

    // Claimed by the worker and being sent right now
    Sending = 1,

    // The send was refused. The row stays so that the author sees why
    Failed = 2,
}
