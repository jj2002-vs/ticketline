using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketline.Api.Data.Migrations
{
    /// <summary>
    /// Drops <c>tickets.first_responded_at</c>, which nothing wrote: the met first-response SLA clock records when an
    /// agent first replied publicly.
    /// </summary>
    public partial class DropTicketFirstRespondedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "first_responded_at",
                table: "tickets");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "first_responded_at",
                table: "tickets",
                type: "timestamp with time zone",
                nullable: true);
        }
    }
}
