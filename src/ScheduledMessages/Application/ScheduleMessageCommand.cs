using FluentValidation;
using Microsoft.Extensions.Logging;
using ScheduledMessages.Domain;

namespace ScheduledMessages.Application;

/// <summary>
/// "Send later". Membership and the reply target are checked now, so the author hears about a mistake while
/// composing. The send checks them again at its time.
/// </summary>
public sealed record ScheduleMessageCommand(
    Guid ChannelId, Guid SenderId, string Content, Guid? ReplyToMessageId, DateTime ScheduledForUtc);

public sealed class ScheduleMessageCommandValidator : AbstractValidator<ScheduleMessageCommand>
{
    public ScheduleMessageCommandValidator(TimeProvider clock)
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

public sealed class ScheduleMessageCommandHandler(
    ISchedulingRepository scheduling,
    IChannelDirectory channels,
    IValidator<ScheduleMessageCommand> validator,
    ILogger<ScheduleMessageCommandHandler> logger)
{
    public async Task<Result<Guid>> Handle(ScheduleMessageCommand request, CancellationToken cancellationToken = default)
    {
        if (validator.Validate(request).Errors is [var broken, ..])
        {
            return Result.Failure<Guid>(broken.ErrorMessage, broken.ErrorCode);
        }

        if (!await channels.IsMemberAsync(request.ChannelId, request.SenderId, cancellationToken))
        {
            return Result.Failure<Guid>("You must be a member to send messages to this channel", "MustBeMemberToSendMessages");
        }

        if (await scheduling.CountOpenScheduledAsync(request.SenderId, cancellationToken) >= MessageScheduling.MaxPendingMessagesPerUser)
        {
            return Result.Failure<Guid>("Too many scheduled messages", "TooManyScheduledMessages");
        }

        if (request.ReplyToMessageId is { } quotedId
            && !await channels.MessageExistsInChannelAsync(quotedId, request.ChannelId, cancellationToken))
        {
            return Result.Failure<Guid>("Reply target message does not belong to this channel", "ReplyTargetNotInChannel");
        }

        var scheduled = new ScheduledMessage(
            request.ChannelId, request.SenderId, request.Content, request.ReplyToMessageId, request.ScheduledForUtc);

        await scheduling.AddScheduledAsync(scheduled, cancellationToken);
        await scheduling.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "User {UserId} scheduled message {ScheduledId} for channel {ChannelId} at {DueUtc:u}",
            request.SenderId, scheduled.Id, request.ChannelId, request.ScheduledForUtc);
        return Result.Success(scheduled.Id);
    }
}
