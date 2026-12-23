using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ScheduledMessages.Domain;

namespace ScheduledMessages.Persistence;

public sealed class ScheduledMessageConfiguration : IEntityTypeConfiguration<ScheduledMessage>
{
    public void Configure(EntityTypeBuilder<ScheduledMessage> builder)
    {
        builder.ToTable("scheduled_messages");
        builder.HasKey(m => m.Id);

        builder.Property(m => m.Id).HasColumnName("id");
        builder.Property(m => m.ChannelId).HasColumnName("channel_id").IsRequired();
        builder.Property(m => m.SenderId).HasColumnName("sender_id").IsRequired();
        builder.Property(m => m.Content).HasColumnName("content").HasMaxLength(ScheduledMessage.MaxContentLength).IsRequired();
        builder.Property(m => m.ReplyToMessageId).HasColumnName("reply_to_message_id");
        builder.Property(m => m.ScheduledForUtc).HasColumnName("scheduled_for_utc")
            .HasColumnType("timestamp with time zone").IsRequired();

        // Concurrency token: an edit saved from a reading made before the worker took the message must fail
        builder.Property(m => m.Status).HasColumnName("status").HasConversion<int>().IsRequired().IsConcurrencyToken();
        builder.Property(m => m.ClaimedAtUtc).HasColumnName("claimed_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(m => m.FailureCode).HasColumnName("failure_code").HasMaxLength(100);
        builder.Property(m => m.CreatedAtUtc).HasColumnName("created_at_utc")
            .HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(m => m.UpdatedAtUtc).HasColumnName("updated_at_utc")
            .HasColumnType("timestamp with time zone").IsRequired();

        // The worker's sweep: rows that are waiting, or claimed by a process that died
        builder.HasIndex(m => new { m.Status, m.ScheduledForUtc }).HasDatabaseName("ix_scheduled_messages_status_due");

        // The author's list in one channel, soonest first
        builder.HasIndex(m => new { m.SenderId, m.ChannelId, m.ScheduledForUtc })
            .HasDatabaseName("ix_scheduled_messages_sender_channel");
    }
}

public sealed class MessageReminderConfiguration : IEntityTypeConfiguration<MessageReminder>
{
    public void Configure(EntityTypeBuilder<MessageReminder> builder)
    {
        builder.ToTable("message_reminders");
        builder.HasKey(r => r.Id);

        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(r => r.ChannelId).HasColumnName("channel_id").IsRequired();
        builder.Property(r => r.MessageId).HasColumnName("message_id").IsRequired();
        builder.Property(r => r.RemindAtUtc).HasColumnName("remind_at_utc")
            .HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(r => r.ClaimedAtUtc).HasColumnName("claimed_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(r => r.CreatedAtUtc).HasColumnName("created_at_utc")
            .HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(r => r.UpdatedAtUtc).HasColumnName("updated_at_utc")
            .HasColumnType("timestamp with time zone").IsRequired();

        // One reminder per user per message. The upsert in the repository relies on this index
        builder.HasIndex(r => new { r.UserId, r.MessageId }).IsUnique().HasDatabaseName("ix_message_reminders_user_message");
        builder.HasIndex(r => r.RemindAtUtc).HasDatabaseName("ix_message_reminders_remind_at");
        builder.HasIndex(r => new { r.UserId, r.ChannelId }).HasDatabaseName("ix_message_reminders_user_channel");
    }
}
