using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ScheduledMessages.Application;
using ScheduledMessages.Domain;

namespace ScheduledMessages.Worker;

/// <summary>
/// Sends scheduled messages and fires message reminders when they fall due. A scheduled message goes out through
/// IMessageSender, like pressing Send. Each row is claimed with a conditional UPDATE, so two sweeps never take the
/// same one, and the row's id is the send's idempotency key, so a send that is tried again lands once.
/// </summary>
public sealed class SchedulingWorker(IServiceProvider serviceProvider, TimeProvider clock, ILogger<SchedulingWorker> logger)
    : BackgroundService
{
    // People pick minutes, so being more exact buys nothing
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private const int BatchLimit = 50;

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Scheduling worker started, sweep interval {Interval}", Interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SendDueMessagesAsync(stoppingToken);
                await FireDueRemindersAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The scheduling sweep failed, retrying next cycle");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public async Task SendDueMessagesAsync(CancellationToken ct = default)
    {
        // Only ids are listed. Each row is read when it is claimed, because a long batch gives its author time
        // to edit it in between
        List<Guid> due;
        using (var scope = serviceProvider.CreateScope())
        {
            var nowUtc = UtcNow;
            due = await scope.ServiceProvider.GetRequiredService<ISchedulingRepository>()
                .GetDueScheduledIdsAsync(nowUtc, nowUtc - MessageScheduling.StaleClaimAfter, BatchLimit, ct);
        }

        foreach (var id in due)
        {
            // A scope per message: a send that fails half-way must not leave tracked state behind for the next one
            using var scope = serviceProvider.CreateScope();
            var scheduling = scope.ServiceProvider.GetRequiredService<ISchedulingRepository>();

            var claimedAt = UtcNow;
            var row = await scheduling.ClaimScheduledAsync(id, claimedAt, claimedAt - MessageScheduling.StaleClaimAfter, ct);
            if (row is null)
            {
                continue;
            }

            try
            {
                var outcome = await TrySendAsync(scope.ServiceProvider, row, ct);
                if (outcome is null)
                {
                    // Not cancellable: a message that went out must not wait for the claim to go stale
                    await scheduling.DeleteSentScheduledAsync(row.Id, CancellationToken.None);
                    logger.LogInformation(
                        "Sent scheduled message {ScheduledId} to channel {ChannelId} (was due {DueUtc:u})",
                        row.Id, row.ChannelId, row.ScheduledForUtc);
                }
                else
                {
                    await scheduling.MarkScheduledFailedAsync(row.Id, claimedAt, outcome, ct);
                    logger.LogWarning(
                        "Scheduled message {ScheduledId} to channel {ChannelId} was refused: {Code}",
                        row.Id, row.ChannelId, outcome);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // One bad row must not hold up the rest of the batch. Its claim goes stale and it is tried again,
                // until it has kept failing for GiveUpAfter past its time
                logger.LogError(ex, "Scheduled message {ScheduledId} failed to send", row.Id);
                if (UtcNow - row.ScheduledForUtc > MessageScheduling.GiveUpAfter)
                {
                    await scheduling.MarkScheduledFailedAsync(row.Id, claimedAt, "SendFailed", ct);
                }
            }
        }
    }

    public async Task FireDueRemindersAsync(CancellationToken ct = default)
    {
        using var scope = serviceProvider.CreateScope();
        var scheduling = scope.ServiceProvider.GetRequiredService<ISchedulingRepository>();
        var channels = scope.ServiceProvider.GetRequiredService<IChannelDirectory>();
        var notifier = scope.ServiceProvider.GetRequiredService<IReminderNotifier>();

        var nowUtc = UtcNow;
        var staleBefore = nowUtc - MessageScheduling.StaleClaimAfter;
        var due = await scheduling.GetDueRemindersAsync(nowUtc, staleBefore, BatchLimit, ct);

        foreach (var reminder in due)
        {
            if (!await scheduling.TryClaimReminderAsync(reminder.Id, nowUtc, staleBefore, ct))
            {
                continue;
            }

            try
            {
                // Gone, deleted, or no longer theirs to read: the reminder ends without a word
                var message = await channels.GetMessageAsync(reminder.MessageId, ct);
                if (message is null || message.IsDeleted
                    || !await channels.IsMemberAsync(reminder.ChannelId, reminder.UserId, ct))
                {
                    await scheduling.DeleteClaimedReminderAsync(reminder.Id, nowUtc, ct);
                    continue;
                }

                await notifier.NotifyAsync(
                    reminder.UserId, reminder.ChannelId, reminder.MessageId, message.ChannelName,
                    MessageScheduling.ReminderExcerpt(message.Content), ct);

                // Only the claimed row: a reminder the user set again while this one fired lives on.
                // Not cancellable: one already delivered must not fire again after a restart
                await scheduling.DeleteClaimedReminderAsync(reminder.Id, nowUtc, CancellationToken.None);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // As with scheduled messages: the rest of the batch still fires, and a reminder that keeps
                // failing is dropped once it is GiveUpAfter overdue
                logger.LogError(ex, "Reminder {ReminderId} failed to fire", reminder.Id);
                if (UtcNow - reminder.RemindAtUtc > MessageScheduling.GiveUpAfter)
                {
                    await scheduling.DeleteClaimedReminderAsync(reminder.Id, nowUtc, ct);
                }
            }
        }
    }

    // Null means sent. Otherwise the code the author is shown
    private static async Task<string?> TrySendAsync(IServiceProvider services, ScheduledMessage row, CancellationToken ct)
    {
        // A quoted message that is gone does not stop the message: it goes out without the quote
        var replyTo = row.ReplyToMessageId;
        if (replyTo is { } quotedId
            && !await services.GetRequiredService<IChannelDirectory>().MessageExistsInChannelAsync(quotedId, row.ChannelId, ct))
        {
            replyTo = null;
        }

        var result = await services.GetRequiredService<IMessageSender>()
            .SendAsync(row.ChannelId, row.SenderId, row.Content, replyTo, clientMessageId: row.Id, ct);
        return result.IsSuccess ? null : result.Code ?? "SendFailed";
    }
}
