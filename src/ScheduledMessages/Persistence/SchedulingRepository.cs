using Microsoft.EntityFrameworkCore;
using ScheduledMessages.Application;
using ScheduledMessages.Domain;

namespace ScheduledMessages.Persistence;

public sealed class SchedulingRepository(SchedulingDbContext context) : ISchedulingRepository
{
    public async Task AddScheduledAsync(ScheduledMessage message, CancellationToken cancellationToken = default) =>
        await context.ScheduledMessages.AddAsync(message, cancellationToken);

    public Task<ScheduledMessage?> GetScheduledForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.ScheduledMessages.FirstOrDefaultAsync(m => m.Id == id, cancellationToken);

    public Task<int> CountOpenScheduledAsync(Guid senderId, CancellationToken cancellationToken = default) =>
        context.ScheduledMessages.CountAsync(m => m.SenderId == senderId, cancellationToken);

    public Task<List<ScheduledMessageDto>> GetScheduledForSenderAsync(
        Guid senderId, Guid channelId, CancellationToken cancellationToken = default) =>
        context.ScheduledMessages.AsNoTracking()
            .Where(m => m.SenderId == senderId && m.ChannelId == channelId)
            .OrderBy(m => m.ScheduledForUtc).ThenBy(m => m.Id)
            .Select(m => new ScheduledMessageDto(
                m.Id, m.ChannelId, m.Content, m.ReplyToMessageId, m.ScheduledForUtc, m.Status.ToString(), m.FailureCode))
            .ToListAsync(cancellationToken);

    public async Task<bool> DeleteScheduledAsync(Guid id, Guid senderId, CancellationToken cancellationToken = default) =>
        await context.ScheduledMessages
            .Where(m => m.Id == id && m.SenderId == senderId && m.Status != ScheduledMessageStatus.Sending)
            .ExecuteDeleteAsync(cancellationToken) > 0;

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => context.SaveChangesAsync(cancellationToken);

    public Task<List<Guid>> GetDueScheduledIdsAsync(
        DateTime nowUtc, DateTime staleClaimBeforeUtc, int limit, CancellationToken cancellationToken = default) =>
        context.ScheduledMessages
            .Where(m => (m.Status == ScheduledMessageStatus.Pending && m.ScheduledForUtc <= nowUtc)
                || (m.Status == ScheduledMessageStatus.Sending && m.ClaimedAtUtc < staleClaimBeforeUtc))
            .OrderBy(m => m.ScheduledForUtc).ThenBy(m => m.Id)
            .Select(m => m.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<ScheduledMessage?> ClaimScheduledAsync(
        Guid id, DateTime nowUtc, DateTime staleClaimBeforeUtc, CancellationToken cancellationToken = default)
    {
        // The WHERE repeats the due condition, so a row cancelled or moved after it was listed, or already taken
        // by another sweep, is simply not claimed
        var claimed = await context.ScheduledMessages
            .Where(m => m.Id == id
                && ((m.Status == ScheduledMessageStatus.Pending && m.ScheduledForUtc <= nowUtc)
                    || (m.Status == ScheduledMessageStatus.Sending && m.ClaimedAtUtc < staleClaimBeforeUtc)))
            .ExecuteUpdateAsync(
                s => s.SetProperty(m => m.Status, ScheduledMessageStatus.Sending).SetProperty(m => m.ClaimedAtUtc, nowUtc),
                cancellationToken) > 0;
        if (!claimed)
        {
            return null;
        }

        // Read after the claim, never before it. The author may have changed the text since the sweep listed the
        // row, and once it is Sending nobody else can change it
        return await context.ScheduledMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
    }

    public Task MarkScheduledFailedAsync(
        Guid id, DateTime claimedAtUtc, string failureCode, CancellationToken cancellationToken = default) =>
        context.ScheduledMessages
            .Where(m => m.Id == id && m.Status == ScheduledMessageStatus.Sending && m.ClaimedAtUtc == claimedAtUtc)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(m => m.Status, ScheduledMessageStatus.Failed)
                    .SetProperty(m => m.FailureCode, failureCode)
                    .SetProperty(m => m.ClaimedAtUtc, (DateTime?)null)
                    .SetProperty(m => m.UpdatedAtUtc, DateTime.UtcNow),
                cancellationToken);

    public Task DeleteSentScheduledAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.ScheduledMessages.Where(m => m.Id == id).ExecuteDeleteAsync(cancellationToken);

    public async Task UpsertReminderAsync(
        Guid userId, Guid channelId, Guid messageId, DateTime remindAtUtc, CancellationToken cancellationToken = default)
    {
        // INSERT ... ON CONFLICT: setting a reminder again just moves it, and a double tap cannot trip the
        // unique index. Clearing claimed_at_utc is what lets a reminder set again while it fires survive
        var id = Guid.CreateVersion7();
        var now = DateTime.UtcNow;
        await context.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO message_reminders (id, user_id, channel_id, message_id, remind_at_utc, claimed_at_utc, created_at_utc, updated_at_utc)
            VALUES ({id}, {userId}, {channelId}, {messageId}, {remindAtUtc}, NULL, {now}, {now})
            ON CONFLICT (user_id, message_id) DO UPDATE
            SET remind_at_utc = EXCLUDED.remind_at_utc, claimed_at_utc = NULL, updated_at_utc = EXCLUDED.updated_at_utc",
            cancellationToken);
    }

    public Task<bool> HasReminderAsync(Guid userId, Guid messageId, CancellationToken cancellationToken = default) =>
        context.MessageReminders.AnyAsync(r => r.UserId == userId && r.MessageId == messageId, cancellationToken);

    public Task<int> CountRemindersAsync(Guid userId, CancellationToken cancellationToken = default) =>
        context.MessageReminders.CountAsync(r => r.UserId == userId, cancellationToken);

    public async Task<bool> RemoveReminderAsync(Guid userId, Guid messageId, CancellationToken cancellationToken = default) =>
        await context.MessageReminders
            .Where(r => r.UserId == userId && r.MessageId == messageId)
            .ExecuteDeleteAsync(cancellationToken) > 0;

    public Task<List<MessageReminderDto>> GetRemindersForUserAsync(
        Guid userId, Guid channelId, CancellationToken cancellationToken = default) =>
        context.MessageReminders.AsNoTracking()
            .Where(r => r.UserId == userId && r.ChannelId == channelId)
            .OrderBy(r => r.RemindAtUtc).ThenBy(r => r.Id)
            .Select(r => new MessageReminderDto(r.MessageId, r.RemindAtUtc))
            .ToListAsync(cancellationToken);

    public Task<List<MessageReminder>> GetDueRemindersAsync(
        DateTime nowUtc, DateTime staleClaimBeforeUtc, int limit, CancellationToken cancellationToken = default) =>
        context.MessageReminders.AsNoTracking()
            .Where(r => r.RemindAtUtc <= nowUtc && (r.ClaimedAtUtc == null || r.ClaimedAtUtc < staleClaimBeforeUtc))
            .OrderBy(r => r.RemindAtUtc).ThenBy(r => r.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<bool> TryClaimReminderAsync(
        Guid id, DateTime nowUtc, DateTime staleClaimBeforeUtc, CancellationToken cancellationToken = default) =>
        await context.MessageReminders
            .Where(r => r.Id == id && r.RemindAtUtc <= nowUtc && (r.ClaimedAtUtc == null || r.ClaimedAtUtc < staleClaimBeforeUtc))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ClaimedAtUtc, nowUtc), cancellationToken) > 0;

    public Task DeleteClaimedReminderAsync(Guid id, DateTime claimedAtUtc, CancellationToken cancellationToken = default) =>
        context.MessageReminders
            .Where(r => r.Id == id && r.ClaimedAtUtc == claimedAtUtc)
            .ExecuteDeleteAsync(cancellationToken);
}
