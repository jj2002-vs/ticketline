using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Data;

namespace Ticketline.Api.Teams;

/// <summary>
/// Puts the demo agents into teams (Development only, alongside the demo users).
/// Safe to run on every start: it only adds what's missing and never removes anything.
/// </summary>
public static class TeamSeeder
{
    private const string Tom = "agent@ticketline.test";
    private const string Alex = "admin@ticketline.test";

    private static readonly (string Email, int TeamId)[] Memberships =
    [
        (Tom, TeamIds.ServiceDesk),
        (Tom, TeamIds.DesktopSupport),
        (Alex, TeamIds.ServiceDesk),
        (Alex, TeamIds.Infrastructure),
    ];

    private static readonly (int TeamId, string Email)[] Leads =
    [
        (TeamIds.ServiceDesk, Alex),
    ];

    /// <summary>Returns how many memberships it added.</summary>
    public static async Task<int> SeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var db = services.GetRequiredService<TicketlineDbContext>();

        var emails = Memberships.Select(m => m.Email).Concat(Leads.Select(l => l.Email)).Distinct().ToList();
        var userIds = await db.Users
            .Where(u => u.Email != null && emails.Contains(u.Email))
            .ToDictionaryAsync(u => u.Email!, u => u.Id, cancellationToken);

        var existing = (await db.TeamMembers
                .Select(m => new { m.TeamId, m.UserId })
                .ToListAsync(cancellationToken))
            .Select(m => (m.TeamId, m.UserId))
            .ToHashSet();

        var added = 0;
        foreach (var (email, teamId) in Memberships)
        {
            if (userIds.TryGetValue(email, out var userId) && existing.Add((teamId, userId)))
            {
                db.TeamMembers.Add(new TeamMember { TeamId = teamId, UserId = userId });
                added++;
            }
        }

        foreach (var (teamId, email) in Leads)
        {
            var team = await db.Teams.SingleOrDefaultAsync(t => t.Id == teamId, cancellationToken);
            if (team is { LeadId: null } && userIds.TryGetValue(email, out var leadId))
            {
                team.LeadId = leadId; // only fills a gap; never replaces a lead someone chose
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return added;
    }
}
