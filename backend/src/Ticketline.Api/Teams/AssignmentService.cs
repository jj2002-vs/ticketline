using Microsoft.EntityFrameworkCore;
using Ticketline.Api.Data;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

namespace Ticketline.Api.Teams;

/// <summary>
/// Routes a new ticket to its category's default team and, optionally, hands it
/// to the next agent in that team's round-robin.
/// </summary>
public static class AssignmentService
{
    /// <summary>
    /// Sets the ticket's team from its category and, when <paramref name="autoAssign"/>
    /// is on, picks the active Agent/Admin member who has waited longest for a ticket
    /// (never-assigned members first, then by user id). The ticket stays New either way.
    /// </summary>
    /// <remarks>
    /// Must run inside the caller's transaction, before the ticket is saved, so the
    /// member rows stay locked until the ticket insert commits.
    ///
    /// Why a row lock rather than an xmin retry: every creation in the same team
    /// competes for the same few member rows, so under load optimistic retries would
    /// collide over and over. <c>SELECT … FOR UPDATE</c> simply queues the creators
    /// behind one another for the few milliseconds a creation takes.
    ///
    /// Why the pick happens in C#: under READ COMMITTED, a transaction that waited for
    /// the lock gets the re-read (latest committed) row values, but PostgreSQL does not
    /// re-sort rows after such a wait, so <c>ORDER BY last_assigned_at</c> could hand
    /// back a stale order. We only sort by <c>user_id</c>, which never changes, so every
    /// creator takes the locks in the same order (no deadlocks), and then choose the
    /// longest-waiting member from the fresh values we got back.
    /// </remarks>
    public static async Task AssignOnCreateAsync(
        TicketlineDbContext db,
        Ticket ticket,
        bool autoAssign,
        TimeProvider time,
        CancellationToken cancellationToken = default)
    {
        var teamId = await db.Categories
            .Where(c => c.Id == ticket.CategoryId)
            .Select(c => c.DefaultTeamId)
            .SingleOrDefaultAsync(cancellationToken);

        ticket.SetTeam(teamId);
        if (!autoAssign || teamId is not int team)
        {
            return;
        }

        var teamIsActive = await db.Teams
            .Where(t => t.Id == team)
            .Select(t => t.IsActive)
            .SingleOrDefaultAsync(cancellationToken);
        if (!teamIsActive)
        {
            // An inactive team still owns its queue; nobody gets new work from it.
            return;
        }

        var members = await db.TeamMembers
            .FromSqlInterpolated($"""
                SELECT * FROM team_members
                WHERE team_id = {team} AND is_active
                ORDER BY user_id
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
        if (members.Count == 0)
        {
            return;
        }

        var memberIds = members.Select(m => m.UserId).ToList();
        var eligible = await UserEndpoints.AssignableUsers(db)
            .Where(u => memberIds.Contains(u.Id))
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);

        // OrderBy is a stable sort, so ties keep the SQL order: by user id, as PostgreSQL orders uuids.
        var next = members
            .Where(m => eligible.Contains(m.UserId))
            .OrderBy(m => m.LastAssignedAt ?? DateTimeOffset.MinValue)
            .FirstOrDefault();
        if (next is null)
        {
            // Only staff in the team (or nobody active): the ticket waits in the team queue.
            return;
        }

        // Stamped once the locks are held, and always after everyone else in the team, so the queue
        // order is the order tickets were really handed out. The request's own start time won't do:
        // a request that waited for the lock would write an older stamp than the one before it.
        var stamp = ToMicroseconds(time.GetUtcNow());
        if (members.Max(m => m.LastAssignedAt) is { } newest && stamp <= newest)
        {
            stamp = newest.AddTicks(TimeSpan.TicksPerMicrosecond);
        }

        next.LastAssignedAt = stamp;
        ticket.AssignTo(next.UserId, ticket.CreatedAt, openIfNew: false);
    }

    /// <summary>PostgreSQL keeps microseconds, so compare stamps at that precision.</summary>
    private static DateTimeOffset ToMicroseconds(DateTimeOffset value) =>
        new(value.Ticks - value.Ticks % TimeSpan.TicksPerMicrosecond, value.Offset);
}
