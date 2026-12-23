namespace ScheduledMessages.Application;

/// <summary>Deletes the author's scheduled or failed message. A row being sent right now stays.</summary>
public sealed record CancelScheduledMessageCommand(Guid ScheduledId, Guid ChannelId, Guid SenderId);

public sealed class CancelScheduledMessageCommandHandler(ISchedulingRepository scheduling)
{
    public async Task<Result> Handle(CancelScheduledMessageCommand request, CancellationToken cancellationToken = default)
    {
        var scheduled = await scheduling.GetScheduledForUpdateAsync(request.ScheduledId, cancellationToken);
        if (scheduled is null || scheduled.SenderId != request.SenderId || scheduled.ChannelId != request.ChannelId)
        {
            return Result.Failure("Scheduled message not found", "ScheduledMessageNotFound");
        }

        return await scheduling.DeleteScheduledAsync(request.ScheduledId, request.SenderId, cancellationToken)
            ? Result.Success()
            : Result.Failure("The message is being sent right now", "ScheduledMessageBeingSent");
    }
}
