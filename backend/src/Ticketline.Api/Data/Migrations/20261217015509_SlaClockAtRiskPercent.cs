using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketline.Api.Data.Migrations
{
    /// <summary>
    /// Stores each SLA clock's at-risk share with its target, so editing a policy later only affects new clocks.
    /// Existing clocks take the share from the policy for their ticket's current priority.
    /// </summary>
    public partial class SlaClockAtRiskPercent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "at_risk_percent",
                table: "sla_clocks",
                type: "integer",
                nullable: false,
                defaultValue: 75);

            // tickets.priority is the enum's number (1 = Critical … 5 = Planning); sla_policies.priority is its name.
            migrationBuilder.Sql(
                """
                UPDATE sla_clocks AS c
                SET at_risk_percent = p.at_risk_percent
                FROM tickets AS t
                JOIN sla_policies AS p ON p.priority = CASE t.priority
                    WHEN 1 THEN 'Critical'
                    WHEN 2 THEN 'High'
                    WHEN 3 THEN 'Medium'
                    WHEN 4 THEN 'Low'
                    WHEN 5 THEN 'Planning'
                END
                WHERE c.ticket_id = t.id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "at_risk_percent",
                table: "sla_clocks");
        }
    }
}
