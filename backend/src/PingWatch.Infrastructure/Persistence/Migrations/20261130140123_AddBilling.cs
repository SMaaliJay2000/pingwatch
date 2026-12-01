using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PingWatch.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBilling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_accounts_billing_customer_id",
                table: "accounts");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "billing_ends_at",
                table: "accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_price_id",
                table: "accounts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_subscription_id",
                table: "accounts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "billing_updated_at",
                table: "accounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "billing_events",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_billing_events", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_accounts_billing_customer_id",
                table: "accounts",
                column: "billing_customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_accounts_billing_subscription_id",
                table: "accounts",
                column: "billing_subscription_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "billing_events");

            migrationBuilder.DropIndex(
                name: "ix_accounts_billing_customer_id",
                table: "accounts");

            migrationBuilder.DropIndex(
                name: "ix_accounts_billing_subscription_id",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "billing_ends_at",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "billing_price_id",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "billing_subscription_id",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "billing_updated_at",
                table: "accounts");

            migrationBuilder.CreateIndex(
                name: "ix_accounts_billing_customer_id",
                table: "accounts",
                column: "billing_customer_id",
                unique: true);
        }
    }
}
