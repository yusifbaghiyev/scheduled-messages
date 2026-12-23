using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScheduledMessages.Persistence.Migrations;

/// <inheritdoc />
public partial class Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "channel_members",
            columns: table => new
            {
                channel_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_channel_members", x => new { x.channel_id, x.user_id });
            });

        migrationBuilder.CreateTable(
            name: "channels",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_channels", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "message_reminders",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                channel_id = table.Column<Guid>(type: "uuid", nullable: false),
                message_id = table.Column<Guid>(type: "uuid", nullable: false),
                remind_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                claimed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_message_reminders", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "messages",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                channel_id = table.Column<Guid>(type: "uuid", nullable: false),
                sender_id = table.Column<Guid>(type: "uuid", nullable: false),
                content = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                reply_to_message_id = table.Column<Guid>(type: "uuid", nullable: true),
                client_message_id = table.Column<Guid>(type: "uuid", nullable: false),
                is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_messages", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "scheduled_messages",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                channel_id = table.Column<Guid>(type: "uuid", nullable: false),
                sender_id = table.Column<Guid>(type: "uuid", nullable: false),
                content = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                reply_to_message_id = table.Column<Guid>(type: "uuid", nullable: true),
                scheduled_for_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false),
                claimed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                failure_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_scheduled_messages", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_message_reminders_remind_at",
            table: "message_reminders",
            column: "remind_at_utc");

        migrationBuilder.CreateIndex(
            name: "ix_message_reminders_user_channel",
            table: "message_reminders",
            columns: new[] { "user_id", "channel_id" });

        migrationBuilder.CreateIndex(
            name: "ix_message_reminders_user_message",
            table: "message_reminders",
            columns: new[] { "user_id", "message_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_messages_channel_created",
            table: "messages",
            columns: new[] { "channel_id", "created_at_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_messages_sender_client_message",
            table: "messages",
            columns: new[] { "sender_id", "client_message_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_scheduled_messages_sender_channel",
            table: "scheduled_messages",
            columns: new[] { "sender_id", "channel_id", "scheduled_for_utc" });

        migrationBuilder.CreateIndex(
            name: "ix_scheduled_messages_status_due",
            table: "scheduled_messages",
            columns: new[] { "status", "scheduled_for_utc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "channel_members");

        migrationBuilder.DropTable(
            name: "channels");

        migrationBuilder.DropTable(
            name: "message_reminders");

        migrationBuilder.DropTable(
            name: "messages");

        migrationBuilder.DropTable(
            name: "scheduled_messages");
    }
}
