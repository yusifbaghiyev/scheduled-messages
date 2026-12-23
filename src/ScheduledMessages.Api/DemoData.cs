using Microsoft.EntityFrameworkCore;
using ScheduledMessages.Persistence;
using ScheduledMessages.StandIns;

namespace ScheduledMessages.Api;

/// <summary>One channel with two members and one message, so that the sample can be tried without a user system.</summary>
public static class DemoData
{
    public static readonly Guid ChannelId = new("c0000000-0000-0000-0000-000000000001");

    public static readonly Guid FirstUserId = new("a0000000-0000-0000-0000-000000000001");

    public static readonly Guid SecondUserId = new("a0000000-0000-0000-0000-000000000002");

    public static readonly Guid MessageId = new("e0000000-0000-0000-0000-000000000001");

    public static async Task SeedAsync(SchedulingDbContext context)
    {
        if (await context.Channels.AnyAsync())
        {
            return;
        }

        context.Channels.Add(new Channel { Id = ChannelId, Name = "release-planning" });
        context.ChannelMembers.AddRange(
            new ChannelMember { ChannelId = ChannelId, UserId = FirstUserId },
            new ChannelMember { ChannelId = ChannelId, UserId = SecondUserId });
        context.Messages.Add(new Message
        {
            Id = MessageId,
            ChannelId = ChannelId,
            SenderId = SecondUserId,
            Content = "The release notes are ready for review.",
            ClientMessageId = MessageId,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await context.SaveChangesAsync();
    }
}
