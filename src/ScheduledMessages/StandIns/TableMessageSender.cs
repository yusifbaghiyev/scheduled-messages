using Microsoft.EntityFrameworkCore;
using ScheduledMessages.Application;
using ScheduledMessages.Persistence;

namespace ScheduledMessages.StandIns;

/// <summary>
/// Stands in for the send pipeline of the full system: it checks membership and stores the message, nothing more.
/// </summary>
public sealed class TableMessageSender(SchedulingDbContext context, IChannelDirectory channels, TimeProvider clock) : IMessageSender
{
    public async Task<Result> SendAsync(
        Guid channelId, Guid senderId, string content, Guid? replyToMessageId, Guid clientMessageId,
        CancellationToken cancellationToken = default)
    {
        if (!await channels.IsMemberAsync(channelId, senderId, cancellationToken))
        {
            return Result.Failure("You must be a member to send messages to this channel", "MustBeMemberToSendMessages");
        }

        // A repeat of a send that already went through is kept out by the unique index and is still a success
        var id = Guid.CreateVersion7();
        var now = clock.GetUtcNow().UtcDateTime;
        await context.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO messages (id, channel_id, sender_id, content, reply_to_message_id, client_message_id, is_deleted, created_at_utc)
            VALUES ({id}, {channelId}, {senderId}, {content}, {replyToMessageId}, {clientMessageId}, FALSE, {now})
            ON CONFLICT (sender_id, client_message_id) DO NOTHING",
            cancellationToken);
        return Result.Success();
    }
}
