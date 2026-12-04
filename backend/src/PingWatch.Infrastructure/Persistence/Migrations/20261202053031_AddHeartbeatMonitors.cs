using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PingWatch.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHeartbeatMonitors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "grace_sec",
                table: "monitors",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "heartbeat_token",
                table: "monitors",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_ping_at",
                table: "monitors",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_monitors_heartbeat_token",
                table: "monitors",
                column: "heartbeat_token",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_monitors_heartbeat_token",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "grace_sec",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "heartbeat_token",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "last_ping_at",
                table: "monitors");
        }
    }
}
