namespace ScheduledMessages.Application;

/// <summary>
/// For the chat that opens, in one request: the caller's own scheduled and failed messages in one channel,
/// soonest first, and their pending reminders.
/// </summary>
public sealed record GetSchedulingStateQuery(Guid ChannelId, Guid UserId);

public sealed class GetSchedulingStateQueryHandler(ISchedulingRepository scheduling)
{
    public async Task<Result<SchedulingStateDto>> Handle(GetSchedulingStateQuery request, CancellationToken cancellationToken = default)
    {
        var scheduled = await scheduling.GetScheduledForSenderAsync(request.UserId, request.ChannelId, cancellationToken);
        var reminders = await scheduling.GetRemindersForUserAsync(request.UserId, request.ChannelId, cancellationToken);
        return Result.Success(new SchedulingStateDto(scheduled, reminders));
    }
}
