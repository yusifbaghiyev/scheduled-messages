using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScheduledMessages.Application;
using ScheduledMessages.Persistence;

namespace ScheduledMessages.Api;

public sealed record ScheduleMessageRequest(string? Content, DateTime ScheduledForUtc, Guid? ReplyToMessageId = null);

public sealed record RescheduleMessageRequest(string? Content, DateTime ScheduledForUtc);

public sealed record SetMessageReminderRequest(DateTime RemindAtUtc);

/// <summary>
/// Scheduled messages and message reminders in a channel. Every row belongs to its author: the endpoints read and
/// change only the caller's own. The caller is named by the X-User-Id header, which stands in for a sign-in.
/// </summary>
[ApiController]
[Route("api/channels/{channelId:guid}")]
public sealed class SchedulingController : ControllerBase
{
    // The scheduled list and the reminders together, read when the chat opens
    [HttpGet("scheduling")]
    public async Task<IActionResult> GetSchedulingState(
        Guid channelId, [FromServices] GetSchedulingStateQueryHandler handler, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var result = await handler.Handle(new GetSchedulingStateQuery(channelId, userId), cancellationToken);
        return Ok(result.Value);
    }

    [HttpPost("scheduled-messages")]
    public async Task<IActionResult> ScheduleMessage(
        Guid channelId, ScheduleMessageRequest request,
        [FromServices] ScheduleMessageCommandHandler handler, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var result = await handler.Handle(
            new ScheduleMessageCommand(
                channelId, userId, request.Content ?? string.Empty, request.ReplyToMessageId, AsUtc(request.ScheduledForUtc)),
            cancellationToken);
        return result.IsFailure ? Refused(result) : StatusCode(StatusCodes.Status201Created, new { id = result.Value });
    }

    // Also the way to retry a failed message: send its text again with a new time
    [HttpPut("scheduled-messages/{scheduledId:guid}")]
    public async Task<IActionResult> RescheduleMessage(
        Guid channelId, Guid scheduledId, RescheduleMessageRequest request,
        [FromServices] RescheduleMessageCommandHandler handler, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var result = await handler.Handle(
            new RescheduleMessageCommand(
                scheduledId, channelId, userId, request.Content ?? string.Empty, AsUtc(request.ScheduledForUtc)),
            cancellationToken);
        return result.IsFailure ? Refused(result) : Ok(new { message = "Scheduled message updated" });
    }

    [HttpDelete("scheduled-messages/{scheduledId:guid}")]
    public async Task<IActionResult> CancelScheduledMessage(
        Guid channelId, Guid scheduledId,
        [FromServices] CancelScheduledMessageCommandHandler handler, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var result = await handler.Handle(new CancelScheduledMessageCommand(scheduledId, channelId, userId), cancellationToken);
        return result.IsFailure ? Refused(result) : NoContent();
    }

    [HttpPut("messages/{messageId:guid}/reminder")]
    public async Task<IActionResult> SetReminder(
        Guid channelId, Guid messageId, SetMessageReminderRequest request,
        [FromServices] SetMessageReminderCommandHandler handler, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        var remindAtUtc = AsUtc(request.RemindAtUtc);
        var result = await handler.Handle(
            new SetMessageReminderCommand(channelId, messageId, userId, remindAtUtc), cancellationToken);
        return result.IsFailure ? Refused(result) : Ok(new { messageId, remindAtUtc });
    }

    [HttpDelete("messages/{messageId:guid}/reminder")]
    public async Task<IActionResult> RemoveReminder(
        Guid messageId, [FromServices] RemoveMessageReminderCommandHandler handler, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        await handler.Handle(new RemoveMessageReminderCommand(messageId, userId), cancellationToken);
        return NoContent();
    }

    // Not part of scheduling. It shows what the sample sender stored, so that a sent message can be seen
    [HttpGet("messages")]
    public async Task<IActionResult> GetMessages(
        Guid channelId, [FromServices] SchedulingDbContext context, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        if (!await context.ChannelMembers.AnyAsync(m => m.ChannelId == channelId && m.UserId == userId, cancellationToken))
        {
            return NotFound();
        }

        return Ok(await context.Messages.AsNoTracking()
            .Where(m => m.ChannelId == channelId && !m.IsDeleted)
            .OrderBy(m => m.CreatedAtUtc).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.SenderId, m.Content, m.ReplyToMessageId, m.CreatedAtUtc })
            .ToListAsync(cancellationToken));
    }

    private bool TryGetUserId(out Guid userId) =>
        Guid.TryParse(Request.Headers["X-User-Id"].ToString(), out userId) && userId != Guid.Empty;

    private BadRequestObjectResult Refused(Result result) => BadRequest(new { error = result.Error, code = result.Code });

    // The fields are named ...Utc, so a time sent without a zone is taken as UTC
    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();
}
