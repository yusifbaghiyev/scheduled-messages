namespace ScheduledMessages.Application;

public sealed record ChannelMessageInfo(Guid ChannelId, string ChannelName, bool IsDeleted, string Content);

/// <summary>What scheduling needs to know about channels and the messages in them.</summary>
public interface IChannelDirectory
{
    Task<bool> IsMemberAsync(Guid channelId, Guid userId, CancellationToken cancellationToken = default);

    // False for a deleted message too
    Task<bool> MessageExistsInChannelAsync(Guid messageId, Guid channelId, CancellationToken cancellationToken = default);

    Task<ChannelMessageInfo?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken = default);
}
