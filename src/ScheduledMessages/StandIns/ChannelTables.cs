using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ScheduledMessages.StandIns;

// The three tables below stand in for the channels and messages of the full system.
// They hold only what scheduling asks about

public sealed class Channel
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

public sealed class ChannelMember
{
    public Guid ChannelId { get; set; }

    public Guid UserId { get; set; }
}

public sealed class Message
{
    public Guid Id { get; set; }

    public Guid ChannelId { get; set; }

    public Guid SenderId { get; set; }

    public string Content { get; set; } = string.Empty;

    public Guid? ReplyToMessageId { get; set; }

    // The key a repeated send is recognised by. For a scheduled message it is the scheduled row's id
    public Guid ClientMessageId { get; set; }

    public bool IsDeleted { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}

public sealed class ChannelConfiguration : IEntityTypeConfiguration<Channel>
{
    public void Configure(EntityTypeBuilder<Channel> builder)
    {
        builder.ToTable("channels");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id");
        builder.Property(c => c.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
    }
}

public sealed class ChannelMemberConfiguration : IEntityTypeConfiguration<ChannelMember>
{
    public void Configure(EntityTypeBuilder<ChannelMember> builder)
    {
        builder.ToTable("channel_members");
        builder.HasKey(m => new { m.ChannelId, m.UserId });
        builder.Property(m => m.ChannelId).HasColumnName("channel_id");
        builder.Property(m => m.UserId).HasColumnName("user_id");
    }
}

public sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> builder)
    {
        builder.ToTable("messages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).HasColumnName("id");
        builder.Property(m => m.ChannelId).HasColumnName("channel_id").IsRequired();
        builder.Property(m => m.SenderId).HasColumnName("sender_id").IsRequired();
        builder.Property(m => m.Content).HasColumnName("content").HasMaxLength(4096).IsRequired();
        builder.Property(m => m.ReplyToMessageId).HasColumnName("reply_to_message_id");
        builder.Property(m => m.ClientMessageId).HasColumnName("client_message_id").IsRequired();
        builder.Property(m => m.IsDeleted).HasColumnName("is_deleted").IsRequired();
        builder.Property(m => m.CreatedAtUtc).HasColumnName("created_at_utc")
            .HasColumnType("timestamp with time zone").IsRequired();

        // One stored message per sender and key. TableMessageSender leans on this index
        builder.HasIndex(m => new { m.SenderId, m.ClientMessageId }).IsUnique()
            .HasDatabaseName("ix_messages_sender_client_message");
        builder.HasIndex(m => new { m.ChannelId, m.CreatedAtUtc }).HasDatabaseName("ix_messages_channel_created");
    }
}
