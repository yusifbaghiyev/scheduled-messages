using Microsoft.EntityFrameworkCore;
using ScheduledMessages.Application;
using ScheduledMessages.Persistence;

namespace ScheduledMessages.StandIns;

public sealed class ChannelDirectory(SchedulingDbContext context) : IChannelDirectory
{
    public Task<bool> IsMemberAsync(Guid channelId, Guid userId, CancellationToken cancellationToken = default) =>
        context.ChannelMembers.AnyAsync(m => m.ChannelId == channelId && m.UserId == userId, cancellationToken);

    public Task<bool> MessageExistsInChannelAsync(Guid messageId, Guid channelId, CancellationToken cancellationToken = default) =>
        context.Messages.AnyAsync(m => m.Id == messageId && m.ChannelId == channelId && !m.IsDeleted, cancellationToken);

    public Task<ChannelMessageInfo?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken = default) =>
        (from m in context.Messages.AsNoTracking()
         where m.Id == messageId
         join c in context.Channels on m.ChannelId equals c.Id
         select new ChannelMessageInfo(m.ChannelId, c.Name, m.IsDeleted, m.Content))
        .FirstOrDefaultAsync(cancellationToken);
}
