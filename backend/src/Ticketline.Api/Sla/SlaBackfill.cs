using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketline.Api.Data;
using Ticketline.Api.Sla.Rules;
using Ticketline.Api.Tickets;
using Ticketline.Api.Users;

namespace Ticketline.Api.Sla;

/// <summary>
/// Gives SLA clocks to tickets that don't have them: tickets raised before SLAs existed. Runs at startup after the
/// migrations; once every open ticket has both clocks it finds nothing to do, so running it again changes nothing.
/// </summary>
/// <remarks>
/// <para>Each clock is replayed from the ticket's history as well as it's known, against the policy for the ticket's
/// current priority and its team's calendar:</para>
/// <list type="bullet">
/// <item>Both clocks start when the ticket was raised.</item>
/// <item>First response: met at the first reply from IT that the requester could see (internal notes don't count);
/// with no such reply it's stopped when the ticket was resolved, or still running.</item>
/// <item>Resolution: met when the ticket was resolved; for a Pending ticket, paused at its last update (the history
/// doesn't record when it went Pending, so the last change is the best guess); otherwise still running.</item>
/// <item>A clock that ran past its target is stamped breached at its due time, like the sweep does. The sweep then
/// escalates the ones on tickets still being worked on.</item>
/// </list>
/// <para>Closed tickets get no clocks: they're finished, and nothing would ever read them.</para>
/// </remarks>
public static class SlaBackfill
{
    private const int BatchSize = 200;

    /// <summary>Creates the missing clocks and returns how many it created.</summary>
    public static async Task<int> RunAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<TicketlineDbContext>();
        var calendars = services.GetRequiredService<ISlaCalendars>();
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SlaBackfill));

        var policies = await db.SlaPolicies.AsNoTracking().ToDictionaryAsync(p => p.Priority, ct);
        var support = UserEndpoints.AssignableUsers(db).Select(u => u.Id);
        var created = 0;
        var afterId = 0;

        while (true)
        {
            var batch = await db.Tickets
                .AsNoTracking()
                .Where(t => t.Id > afterId && t.Status != TicketStatus.Closed && db.SlaClocks.Count(c => c.TicketId == t.Id) < 2)
                .OrderBy(t => t.Id)
                .Take(BatchSize)
                .Select(t => new TicketHistory(t.Id, t.Status, t.Priority, t.TeamId, t.CreatedAt, t.UpdatedAt, t.ResolvedAt))
                .ToListAsync(ct);
            if (batch.Count == 0)
            {
                break;
            }
            afterId = batch[^1].Id;

            var ids = batch.Select(t => t.Id).ToList();
            var existing = (await db.SlaClocks
                    .AsNoTracking()
                    .Where(c => ids.Contains(c.TicketId))
                    .Select(c => new { c.TicketId, c.Kind })
                    .ToListAsync(ct))
                .ToLookup(c => c.TicketId, c => c.Kind);
            var firstReplies = await db.TicketComments
                .AsNoTracking()
                .Where(c => ids.Contains(c.TicketId) && !c.IsInternal && support.Contains(c.AuthorId))
                .GroupBy(c => c.TicketId)
                .Select(g => new { TicketId = g.Key, At = g.Min(c => c.CreatedAt) })
                .ToDictionaryAsync(r => r.TicketId, r => r.At, ct);

            foreach (var ticket in batch)
            {
                var policy = policies[ticket.Priority];
                var calendar = await calendars.ForTeamAsync(ticket.TeamId, ct);

                if (!existing[ticket.Id].Contains(ClockKind.FirstResponse))
                {
                    var reply = firstReplies.TryGetValue(ticket.Id, out var at) ? at : (DateTimeOffset?)null;
                    Add(ticket.Id, ClockKind.FirstResponse, ReplayFirstResponse(ticket, reply, policy, calendar, now));
                }

                if (!existing[ticket.Id].Contains(ClockKind.Resolution))
                {
                    Add(ticket.Id, ClockKind.Resolution, ReplayResolution(ticket, policy, calendar, now));
                }
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Another instance starting at the same time got there first; it will finish the job.
                logger.LogInformation("Another instance is already adding SLA clocks to older tickets");
                db.ChangeTracker.Clear();
                return created;
            }
            db.ChangeTracker.Clear();
        }

        if (created > 0)
        {
            logger.LogInformation("Added {Count} SLA clocks to tickets raised before SLAs", created);
        }
        return created;

        void Add(int ticketId, ClockKind kind, ClockSnapshot snapshot)
        {
            var clock = new SlaClock { TicketId = ticketId, Kind = kind };
            clock.CopyFrom(snapshot);
            db.SlaClocks.Add(clock);
            created++;
        }
    }

    private static ClockSnapshot ReplayFirstResponse(
        TicketHistory ticket, DateTimeOffset? firstReply, SlaPolicy policy, WorkingCalendar calendar, DateTimeOffset now)
    {
        var clock = SlaClockRules.Start(
            policy.TargetFor(ClockKind.FirstResponse), policy.UsesBusinessHours, policy.AtRiskPercent, ticket.CreatedAt, calendar);
        var resolvedAt = ticket.Status == TicketStatus.Resolved ? ticket.ResolvedAt ?? ticket.UpdatedAt : (DateTimeOffset?)null;

        if (firstReply is { } reply && (resolvedAt is null || reply <= resolvedAt))
        {
            return SlaClockRules.Meet(clock, reply, calendar);
        }

        return resolvedAt is { } resolved
            ? SlaClockRules.Stop(clock, resolved, calendar)
            : SlaClockRules.MarkBreachedIfDue(clock, now);
    }

    private static ClockSnapshot ReplayResolution(
        TicketHistory ticket, SlaPolicy policy, WorkingCalendar calendar, DateTimeOffset now)
    {
        var clock = SlaClockRules.Start(
            policy.TargetFor(ClockKind.Resolution), policy.UsesBusinessHours, policy.AtRiskPercent, ticket.CreatedAt, calendar);

        return ticket.Status switch
        {
            TicketStatus.Resolved => SlaClockRules.Meet(clock, ticket.ResolvedAt ?? ticket.UpdatedAt, calendar),
            TicketStatus.Pending => SlaClockRules.Pause(clock, ticket.UpdatedAt, calendar),
            _ => SlaClockRules.MarkBreachedIfDue(clock, now),
        };
    }

    private sealed record TicketHistory(
        int Id,
        TicketStatus Status,
        Priority Priority,
        int? TeamId,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        DateTimeOffset? ResolvedAt);
}
