using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PingWatch.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHeartbeatSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "expecting_since",
                table: "monitors",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int[]>(
                name: "schedule_days",
                table: "monitors",
                type: "integer[]",
                nullable: true);

            migrationBuilder.AddColumn<int[]>(
                name: "schedule_minutes",
                table: "monitors",
                type: "integer[]",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "schedule_time_zone",
                table: "monitors",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "expecting_since",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "schedule_days",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "schedule_minutes",
                table: "monitors");

            migrationBuilder.DropColumn(
                name: "schedule_time_zone",
                table: "monitors");
        }
    }
}
