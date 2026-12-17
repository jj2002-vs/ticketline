using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketline.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class NotificationEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_failed_at",
                table: "outbound_emails",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reply_to",
                table: "outbound_emails",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "last_failed_at",
                table: "outbound_emails");

            migrationBuilder.DropColumn(
                name: "reply_to",
                table: "outbound_emails");
        }
    }
}
