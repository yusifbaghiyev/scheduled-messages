using FluentValidation;
using ScheduledMessages.Domain;

namespace ScheduledMessages.Application;

/// <summary>
/// "Remind me about this message": one reminder per user per message, and setting it again moves the time.
/// The message must be a live one in a channel the caller is in.
/// </summary>
public sealed record SetMessageReminderCommand(Guid ChannelId, Guid MessageId, Guid UserId, DateTime RemindAtUtc);

public sealed class SetMessageReminderCommandValidator : AbstractValidator<SetMessageReminderCommand>
{
    public SetMessageReminderCommandValidator(TimeProvider clock)
    {
        RuleFor(x => x.RemindAtUtc)
            .Must(t => MessageScheduling.IsWithinWindow(t, clock.GetUtcNow().UtcDateTime))
            .WithMessage("The reminder time must be at least a minute ahead and within a year")
            .WithErrorCode("ReminderTimeOutOfRange");
    }
}

public sealed class SetMessageReminderCommandHandler(
    ISchedulingRepository scheduling,
    IChannelDirectory channels,
    IValidator<SetMessageReminderCommand> validator)
{
    public async Task<Result> Handle(SetMessageReminderCommand request, CancellationToken cancellationToken = default)
    {
        if (validator.Validate(request).Errors is [var broken, ..])
        {
            return Result.Failure(broken.ErrorMessage, broken.ErrorCode);
        }

        var message = await channels.GetMessageAsync(request.MessageId, cancellationToken);
        if (message is null || message.ChannelId != request.ChannelId)
        {
            return Result.Failure("Message not found", "MessageNotFound");
        }

        if (message.IsDeleted)
        {
            return Result.Failure("Cannot set a reminder on a deleted message", "CannotRemindDeletedMessage");
        }

        if (!await channels.IsMemberAsync(request.ChannelId, request.UserId, cancellationToken))
        {
            return Result.Failure("User is not a member of this channel", "NotChannelMember");
        }

        // The cap applies to new reminders. Moving an existing one never hits it
        if (!await scheduling.HasReminderAsync(request.UserId, request.MessageId, cancellationToken)
            && await scheduling.CountRemindersAsync(request.UserId, cancellationToken) >= MessageScheduling.MaxPendingRemindersPerUser)
        {
            return Result.Failure("Too many reminders", "TooManyReminders");
        }

        await scheduling.UpsertReminderAsync(
            request.UserId, request.ChannelId, request.MessageId, request.RemindAtUtc, cancellationToken);
        return Result.Success();
    }
}

/// <summary>Removes the caller's reminder on a message. No reminder is a success too.</summary>
public sealed record RemoveMessageReminderCommand(Guid MessageId, Guid UserId);

public sealed class RemoveMessageReminderCommandHandler(ISchedulingRepository scheduling)
{
    public async Task<Result> Handle(RemoveMessageReminderCommand request, CancellationToken cancellationToken = default)
    {
        await scheduling.RemoveReminderAsync(request.UserId, request.MessageId, cancellationToken);
        return Result.Success();
    }
}
