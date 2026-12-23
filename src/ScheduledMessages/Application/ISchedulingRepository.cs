using ScheduledMessages.Domain;

namespace ScheduledMessages.Application;

/// <summary>
/// Scheduled messages and message reminders. A claim is one conditional UPDATE of one row, so two sweeps, or a
/// restart in the middle of one, never send a row twice.
/// </summary>
public interface ISchedulingRepository
{
    Task AddScheduledAsync(ScheduledMessage message, CancellationToken cancellationToken = default);

    Task<ScheduledMessage?> GetScheduledForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<int> CountOpenScheduledAsync(Guid senderId, CancellationToken cancellationToken = default);

    Task<List<ScheduledMessageDto>> GetScheduledForSenderAsync(
        Guid senderId, Guid channelId, CancellationToken cancellationToken = default);

    // Removes the author's row unless the worker is sending it right now. True when removed
    Task<bool> DeleteScheduledAsync(Guid id, Guid senderId, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    // Due rows: waiting and past their time, or claimed by a process that died
    Task<List<Guid>> GetDueScheduledIdsAsync(
        DateTime nowUtc, DateTime staleClaimBeforeUtc, int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes a due row for sending and returns it as it is at that moment. Null when another sweep already has it,
    /// or it was cancelled or moved to a later time since it was listed.
    /// </summary>
    Task<ScheduledMessage?> ClaimScheduledAsync(
        Guid id, DateTime nowUtc, DateTime staleClaimBeforeUtc, CancellationToken cancellationToken = default);

    // Only for the sweep that still holds the claim made at claimedAtUtc
    Task MarkScheduledFailedAsync(
        Guid id, DateTime claimedAtUtc, string failureCode, CancellationToken cancellationToken = default);

    Task DeleteSentScheduledAsync(Guid id, CancellationToken cancellationToken = default);

    // Sets or moves the user's reminder on a message
    Task UpsertReminderAsync(
        Guid userId, Guid channelId, Guid messageId, DateTime remindAtUtc, CancellationToken cancellationToken = default);

    Task<bool> HasReminderAsync(Guid userId, Guid messageId, CancellationToken cancellationToken = default);

    Task<int> CountRemindersAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<bool> RemoveReminderAsync(Guid userId, Guid messageId, CancellationToken cancellationToken = default);

    Task<List<MessageReminderDto>> GetRemindersForUserAsync(
        Guid userId, Guid channelId, CancellationToken cancellationToken = default);

    Task<List<MessageReminder>> GetDueRemindersAsync(
        DateTime nowUtc, DateTime staleClaimBeforeUtc, int limit, CancellationToken cancellationToken = default);

    Task<bool> TryClaimReminderAsync(
        Guid id, DateTime nowUtc, DateTime staleClaimBeforeUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a reminder the worker claimed, only while it still holds that claim. Setting the reminder again in
    /// between clears the claim on the same row, and that new reminder must survive.
    /// </summary>
    Task DeleteClaimedReminderAsync(Guid id, DateTime claimedAtUtc, CancellationToken cancellationToken = default);
}
