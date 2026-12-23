using FluentValidation;
using ScheduledMessages.Domain;
using ScheduledMessages.Persistence;

namespace ScheduledMessages.Application;

/// <summary>
/// Edits a scheduled message's text and time, or retries a failed one. The reply target stays. Only one that no
/// longer exists is dropped, as the send does.
/// </summary>
public sealed record RescheduleMessageCommand(
    Guid ScheduledId, Guid ChannelId, Guid SenderId, string Content, DateTime ScheduledForUtc);

public sealed class RescheduleMessageCommandValidator : AbstractValidator<RescheduleMessageCommand>
{
    public RescheduleMessageCommandValidator(TimeProvider clock)
    {
        RuleFor(x => x.Content)
            .NotEmpty()
            .WithMessage("Message must have content")
            .WithErrorCode("EmptyMessage")
            .MaximumLength(ScheduledMessage.MaxContentLength)
            .WithMessage($"Message content cannot exceed {ScheduledMessage.MaxContentLength} characters")
            .WithErrorCode("MessageTooLong");
        RuleFor(x => x.ScheduledForUtc)
            .Must(t => MessageScheduling.IsWithinWindow(t, clock.GetUtcNow().UtcDateTime))
            .WithMessage("The scheduled time must be at least a minute ahead and within a year")
            .WithErrorCode("ScheduleTimeOutOfRange");
    }
}

public sealed class RescheduleMessageCommandHandler(
    ISchedulingRepository scheduling,
    IChannelDirectory channels,
    IValidator<RescheduleMessageCommand> validator)
{
    public async Task<Result> Handle(RescheduleMessageCommand request, CancellationToken cancellationToken = default)
    {
        if (validator.Validate(request).Errors is [var broken, ..])
        {
            return Result.Failure(broken.ErrorMessage, broken.ErrorCode);
        }

        var scheduled = await scheduling.GetScheduledForUpdateAsync(request.ScheduledId, cancellationToken);

        // Somebody else's row answers exactly like a missing one
        if (scheduled is null || scheduled.SenderId != request.SenderId || scheduled.ChannelId != request.ChannelId)
        {
            return Result.Failure("Scheduled message not found", "ScheduledMessageNotFound");
        }

        if (!scheduled.TryReschedule(request.Content, request.ScheduledForUtc))
        {
            return Result.Failure("The message is being sent right now", "ScheduledMessageBeingSent");
        }

        if (scheduled.ReplyToMessageId is { } quotedId
            && !await channels.MessageExistsInChannelAsync(quotedId, scheduled.ChannelId, cancellationToken))
        {
            scheduled.DropReplyTarget();
        }

        try
        {
            await scheduling.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (PostgresErrors.IsConcurrencyConflict(ex))
        {
            // The worker took the message after the read above: the old text is already going out
            return Result.Failure("The message is being sent right now", "ScheduledMessageBeingSent");
        }

        return Result.Success();
    }
}
