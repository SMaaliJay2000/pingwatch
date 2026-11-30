using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PingWatch.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAlertQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "send_reminders",
                table: "alert_channels",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "alert_queue",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    monitor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    incident_id = table.Column<Guid>(type: "uuid", nullable: true),
                    channel_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    dedupe_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ssl_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ssl_days_left = table.Column<int>(type: "integer", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    leased_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_alert_queue", x => x.id);
                    table.ForeignKey(
                        name: "fk_alert_queue_alert_channels_channel_id_account_id",
                        columns: x => new { x.channel_id, x.account_id },
                        principalTable: "alert_channels",
                        principalColumns: new[] { "id", "account_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_alert_queue_incidents_incident_id_account_id",
                        columns: x => new { x.incident_id, x.account_id },
                        principalTable: "incidents",
                        principalColumns: new[] { "id", "account_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_alert_queue_monitors_monitor_id_account_id",
                        columns: x => new { x.monitor_id, x.account_id },
                        principalTable: "monitors",
                        principalColumns: new[] { "id", "account_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_alert_queue_channel_id_account_id",
                table: "alert_queue",
                columns: new[] { "channel_id", "account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_alert_queue_channel_id_dedupe_key",
                table: "alert_queue",
                columns: new[] { "channel_id", "dedupe_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_alert_queue_incident_id_account_id",
                table: "alert_queue",
                columns: new[] { "incident_id", "account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_alert_queue_incident_id_channel_id",
                table: "alert_queue",
                columns: new[] { "incident_id", "channel_id" });

            migrationBuilder.CreateIndex(
                name: "ix_alert_queue_monitor_id_account_id",
                table: "alert_queue",
                columns: new[] { "monitor_id", "account_id" });

            migrationBuilder.CreateIndex(
                name: "ix_alert_queue_pending",
                table: "alert_queue",
                column: "next_attempt_at",
                filter: "status = 'pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "alert_queue");

            migrationBuilder.DropColumn(
                name: "send_reminders",
                table: "alert_channels");
        }
    }
}
