using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Ticketline.Api.Data;
using Ticketline.Api.Live;
using Ticketline.Api.Mail.Notifications;
using Ticketline.Api.Sla.Rules;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Sla;

/// <summary>What one sweep did.</summary>
/// <param name="AtRisk">At-risk escalations recorded.</param>
/// <param name="Breached">Breach escalations recorded (each with its internal note).</param>
/// <param name="PriorityRaised">Breaches that raised the ticket's priority (the rest were already P1).</param>
/// <param name="Deferred">Breaches left for the next sweep because the ticket was busy (a clash or deadlock) or failed to escalate.</param>
public sealed record SweepResult(int AtRisk, int Breached, int PriorityRaised, int Deferred);

/// <summary>
/// The time-driven half of SLAs: finds clocks that have crossed their at-risk point or their due time and acts on
/// them. Ticket events (replies, status changes) move clocks elsewhere; this only reacts to time passing.
/// </summary>
/// <remarks>
/// Safe to run twice at once (two API instances, or a slow sweep overlapping the next):
/// <list type="bullet">
/// <item>Escalations are unique per (ticket, clock, kind), so the insert is the once-only guard. A duplicate is caught and skipped.</item>
/// <item>A breach is handled in one transaction that first locks the ticket row, so two sweeps on the same ticket queue up instead of both raising its priority.</item>
/// <item>The breach stamp is a conditional update: it only applies if the clock is still unbreached with the due time that was read.</item>
/// </list>
/// Resolved and Closed tickets are skipped: their clocks are met or stopped, and a late fix isn't escalated after the fact.
/// </remarks>
public sealed class SlaSweep(
    TicketlineDbContext db,
    ISlaCalendars calendars,
    TicketNotifications notifications,
    IServiceProvider services,
    LiveNotifier live,
    ILogger<SlaSweep> logger)
{
    /// <summary>Clocks read per query. Small, so each breach's transaction stays short.</summary>
    public const int BatchSize = 50;

    /// <summary>Stops a huge backlog from making one sweep run for ever; the rest waits for the next tick.</summary>
    private const int MaxBatchesPerPhase = 40;

    private bool _systemUserReady;

    /// <summary>Live events for the breach being worked, published only once its transaction commits.</summary>
    private readonly List<Func<Task>> _afterCommit = [];

    /// <param name="now">The time to sweep as of (the background service passes the real time; tests pass their own).</param>
    /// <param name="ct">Cancels the sweep between steps.</param>
    /// <param name="onlyTicketIds">Limit the sweep to these tickets (tests use this to stay clear of each other's data).</param>
    public async Task<SweepResult> RunOnceAsync(
        DateTimeOffset now, CancellationToken ct, IReadOnlyCollection<int>? onlyTicketIds = null)
    {
        now = now.ToUniversalTime();
        var tally = new Tally();

        // Breaches first: they matter most, and a clock that's already overdue gets a breach, not a stale at-risk warning.
        await SweepBreachesAsync(now, onlyTicketIds, tally, ct);
        await SweepAtRiskAsync(now, onlyTicketIds, tally, ct);

        var result = new SweepResult(tally.AtRisk, tally.Breached, tally.PriorityRaised, tally.Deferred);
        if (result != new SweepResult(0, 0, 0, 0))
        {
            logger.LogInformation(
                "SLA sweep: {AtRisk} at risk, {Breached} breached ({Raised} priority raised), {Deferred} deferred",
                result.AtRisk, result.Breached, result.PriorityRaised, result.Deferred);
        }

        return result;
    }

    // ---- Breaches ----------------------------------------------------------------------------------------------

    private async Task SweepBreachesAsync(DateTimeOffset now, IReadOnlyCollection<int>? only, Tally tally, CancellationToken ct)
    {
        var attempted = new HashSet<ClockKey>();
        for (var batchNumber = 0; batchNumber < MaxBatchesPerPhase; batchNumber++)
        {
            db.ChangeTracker.Clear();
            var batch = await OpenClocks(only)
                .Where(c =>
                    // Running past its due time and not stamped yet…
                    (c.BreachedAt == null && c.DueAt != null && c.DueAt <= now)
                    // …or already stamped (by a pause or target change after the due time) but never escalated.
                    || (c.BreachedAt != null && !db.Escalations.Any(e =>
                        e.TicketId == c.TicketId && e.ClockKind == c.Kind && e.Kind == EscalationKind.Breached)))
                .OrderBy(c => c.BreachedAt ?? c.DueAt)
                .ThenBy(c => c.TicketId)
                .ThenBy(c => c.Kind)
                .Take(BatchSize)
                .Select(c => new ClockKey(c.TicketId, c.Kind))
                .ToListAsync(ct);

            var fresh = batch.Where(attempted.Add).ToList();
            if (fresh.Count == 0)
            {
                return; // nothing left, or only clocks this run already tried (deferred ones wait for the next tick)
            }

            await EnsureSystemUserAsync(ct);
            foreach (var key in fresh)
            {
                ct.ThrowIfCancellationRequested();
                switch (await BreachAsync(key, now, ct))
                {
                    case BreachOutcome.Raised:
                        tally.Breached++;
                        tally.PriorityRaised++;
                        break;
                    case BreachOutcome.Escalated:
                        tally.Breached++;
                        break;
                    case BreachOutcome.Deferred:
                        tally.Deferred++;
                        break;
                }
            }

            if (batch.Count < BatchSize)
            {
                return;
            }
        }
    }

    private async Task<BreachOutcome> BreachAsync(ClockKey key, DateTimeOffset now, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var (outcome, commit) = await BreachInTransactionAsync(key, now, ct);
            if (commit)
            {
                await transaction.CommitAsync(ct);
                foreach (var publish in _afterCommit)
                {
                    await publish();
                }
            }
            return outcome; // disposing without a commit rolls back
        }
        catch (Exception ex) when (IsLockClash(ex))
        {
            logger.LogInformation("SLA sweep: TL-{TicketId} was busy ({Clock}); leaving it for the next sweep", key.TicketId, key.Kind);
            return BreachOutcome.Deferred;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Breaches are worked oldest first, so a ticket that fails every time (say its working hours can no longer
            // fit its targets) would otherwise stop every sweep at the same place and nothing after it would escalate.
            logger.LogWarning(ex, "SLA sweep: couldn't escalate TL-{TicketId} ({Clock}); leaving it for the next sweep", key.TicketId, key.Kind);
            return BreachOutcome.Deferred;
        }
        finally
        {
            _afterCommit.Clear();
            db.ChangeTracker.Clear();
        }
    }

    private async Task<(BreachOutcome Outcome, bool Commit)> BreachInTransactionAsync(ClockKey key, DateTimeOffset now, CancellationToken ct)
    {
        // Lock the ticket first, so a second sweep working on this ticket waits here until this one commits,
        // then sees what it did.
        await db.LockTicketRowAsync(key.TicketId, ct);

        var clock = await db.SlaClocks.AsNoTracking()
            .SingleOrDefaultAsync(c => c.TicketId == key.TicketId && c.Kind == key.Kind, ct);
        if (clock is null || clock.MetAt is not null)
        {
            return (BreachOutcome.Skipped, false);
        }

        DateTimeOffset breachedAt;
        if (clock.BreachedAt is { } stamped)
        {
            // Stamped earlier. Escalations for this ticket are only written under the lock held above, so this
            // check is reliable; the unique key is the backstop.
            var escalated = await db.Escalations.AnyAsync(e =>
                e.TicketId == key.TicketId && e.ClockKind == key.Kind && e.Kind == EscalationKind.Breached, ct);
            if (escalated)
            {
                return (BreachOutcome.Skipped, false);
            }
            breachedAt = stamped;
        }
        else
        {
            var marked = SlaClockRules.MarkBreachedIfDue(clock.ToSnapshot(), now);
            if (marked.BreachedAt is not { } due)
            {
                return (BreachOutcome.Skipped, false); // not due any more (paused or retargeted since it was read)
            }

            var updated = await db.SlaClocks
                .Where(c => c.TicketId == key.TicketId && c.Kind == key.Kind
                    && c.MetAt == null && c.BreachedAt == null && c.DueAt == clock.DueAt)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.BreachedAt, due), ct);
            if (updated == 0)
            {
                return (BreachOutcome.Skipped, false); // someone else stamped or moved it first
            }
            breachedAt = due;
        }

        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();
            var ticket = await db.Tickets.Include(t => t.Team).SingleOrDefaultAsync(t => t.Id == key.TicketId, ct);
            if (ticket is null || ticket.Status is TicketStatus.Resolved or TicketStatus.Closed)
            {
                return (BreachOutcome.Skipped, false);
            }

            var before = ticket.Priority;
            if (BreachEscalation.RaiseOneLevel(ticket.Impact, ticket.Urgency) is { } raised)
            {
                ticket.SetPriorityInputs(raised.Impact, raised.Urgency);
                ticket.UpdatedAt = now;
            }
            var after = ticket.Priority;

            var escalation = new Escalation
            {
                TicketId = ticket.Id,
                Kind = EscalationKind.Breached,
                ClockKind = key.Kind,
                OccurredAt = breachedAt,
                NotifiedUserId = ticket.Team?.LeadId,
                PriorityBefore = before,
                PriorityAfter = after,
            };
            db.Escalations.Add(escalation);
            // The lead's email is saved with the escalation, so a duplicate (rolled back below) sends nothing.
            await notifications.EscalatedAsync(ticket, escalation, breachedAt, ct);

            var calendar = await calendars.ForTeamAsync(ticket.TeamId, ct);
            if (after != before)
            {
                await RetargetOtherClocksAsync(ticket.Id, key.Kind, after, now, calendar, ct);
            }

            db.TicketComments.Add(TicketComment.Create(
                ticket.Id, SystemUser.Id, BreachNote(key.Kind, breachedAt, before, after, calendar.TimeZone, now), isInternal: true, now));

            try
            {
                // EF Core wraps this in a savepoint, so a failure here leaves the transaction usable.
                await db.SaveChangesAsync(ct);
                QueueBreachEvents(ticket.Id, ticket.RequesterId, ticket.Team?.LeadId, raisedPriority: after != before, ct);
                return (after != before ? BreachOutcome.Raised : BreachOutcome.Escalated, true);
            }
            catch (DbUpdateException ex) when (IsDuplicateEscalation(ex))
            {
                // Already escalated (another sweep, or before a crash). Keep the stamp; do nothing else.
                var ticketId = key.TicketId;
                _afterCommit.Add(() =>
                {
                    live.SlaChanged(ticketId);
                    return Task.CompletedTask;
                });
                return (BreachOutcome.Skipped, true);
            }
            catch (DbUpdateConcurrencyException) when (attempt == 1)
            {
                // The ticket changed under us; read it again and redo the work once.
            }
            catch (DbUpdateConcurrencyException)
            {
                return (BreachOutcome.Deferred, false);
            }
        }
    }

    /// <summary>
    /// After a priority raise, the ticket's other unmet clock takes the new priority's target, hours mode and at-risk
    /// share, keeping the time it has already counted. The clock that breached keeps its target: it's done.
    /// </summary>
    private async Task RetargetOtherClocksAsync(
        int ticketId, ClockKind breached, Priority priority, DateTimeOffset now, WorkingCalendar calendar, CancellationToken ct)
    {
        var policy = await db.SlaPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.Priority == priority, ct);
        if (policy is null)
        {
            logger.LogWarning("No SLA policy for {Priority}; TL-{TicketId}'s other clocks keep their targets", priority, ticketId);
            return;
        }

        var others = await db.SlaClocks
            .Where(c => c.TicketId == ticketId && c.Kind != breached && c.MetAt == null)
            .ToListAsync(ct);

        foreach (var other in others)
        {
            var target = new ClockTarget(policy.TargetFor(other.Kind), policy.UsesBusinessHours, policy.AtRiskPercent);
            other.CopyFrom(SlaClockRules.ChangeTarget(other.ToSnapshot(), target, now, calendar));
        }
    }

    // ---- At risk -----------------------------------------------------------------------------------------------

    private async Task SweepAtRiskAsync(DateTimeOffset now, IReadOnlyCollection<int>? only, Tally tally, CancellationToken ct)
    {
        var attempted = new HashSet<ClockKey>();
        for (var batchNumber = 0; batchNumber < MaxBatchesPerPhase; batchNumber++)
        {
            db.ChangeTracker.Clear();
            var batch = await OpenClocks(only)
                .Where(c => c.BreachedAt == null
                    && c.RunningSince != null
                    && c.AtRiskAt != null && c.AtRiskAt <= now
                    && (c.DueAt == null || c.DueAt > now)
                    && !db.Escalations.Any(e =>
                        e.TicketId == c.TicketId && e.ClockKind == c.Kind && e.Kind == EscalationKind.AtRisk))
                .OrderBy(c => c.AtRiskAt)
                .ThenBy(c => c.TicketId)
                .ThenBy(c => c.Kind)
                .Take(BatchSize)
                .Select(c => new { Clock = c, LeadId = c.Ticket.Team == null ? null : c.Ticket.Team.LeadId })
                .ToListAsync(ct);

            var fresh = batch.Where(row => attempted.Add(new ClockKey(row.Clock.TicketId, row.Clock.Kind))).ToList();
            if (fresh.Count == 0)
            {
                return;
            }

            foreach (var row in fresh)
            {
                ct.ThrowIfCancellationRequested();
                if (!SlaClockRules.IsAtRiskDue(row.Clock.ToSnapshot(), now))
                {
                    continue;
                }

                db.ChangeTracker.Clear();
                var escalation = new Escalation
                {
                    TicketId = row.Clock.TicketId,
                    Kind = EscalationKind.AtRisk,
                    ClockKind = row.Clock.Kind,
                    OccurredAt = row.Clock.AtRiskAt!.Value,
                    NotifiedUserId = row.LeadId,
                };
                db.Escalations.Add(escalation);
                if (notifications.Enabled && row.LeadId is not null)
                {
                    var ticket = await db.Tickets.AsNoTracking().SingleAsync(t => t.Id == row.Clock.TicketId, ct);
                    await notifications.EscalatedAsync(ticket, escalation, row.Clock.DueAt, ct);
                }

                try
                {
                    await db.SaveChangesAsync(ct);
                    tally.AtRisk++;
                    live.SlaChanged(row.Clock.TicketId);
                    if (row.LeadId is { } lead)
                    {
                        live.EscalationCreated(row.Clock.TicketId, lead);
                    }
                }
                catch (DbUpdateException ex) when (IsDuplicateEscalation(ex))
                {
                    // Another sweep recorded it first.
                }
                finally
                {
                    db.ChangeTracker.Clear();
                }
            }

            if (batch.Count < BatchSize)
            {
                return;
            }
        }
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    /// <summary>
    /// What a committed breach tells open browsers: the SLA change and the internal note (agents), a priority
    /// raise (the requester too, who can see priority), and the escalation (its lead only).
    /// </summary>
    private void QueueBreachEvents(int ticketId, Guid requesterId, Guid? leadId, bool raisedPriority, CancellationToken ct) =>
        _afterCommit.Add(async () =>
        {
            live.SlaChanged(ticketId);
            await live.CommentAsync(LiveEventKinds.CommentAdded, ticketId, requesterId, isInternal: true, SystemUser.Id, ct);
            if (raisedPriority)
            {
                await live.TicketAsync(LiveEventKinds.TicketUpdated, ticketId, requesterId, SystemUser.Id, [LiveTicketFields.Priority], ct);
            }
            if (leadId is { } lead)
            {
                live.EscalationCreated(ticketId, lead);
            }
        });

    /// <summary>Unmet clocks on tickets still being worked.</summary>
    private IQueryable<SlaClock> OpenClocks(IReadOnlyCollection<int>? only)
    {
        // Listed as the statuses still being worked rather than "not Resolved and not Closed": PostgreSQL can then
        // use the status index, instead of reading every ticket ever raised on each tick.
        var clocks = db.SlaClocks.AsNoTracking().Where(c =>
            c.MetAt == null
            && TicketWorkflow.ActiveStatuses.Contains(c.Ticket.Status));
        return only is null ? clocks : clocks.Where(c => only.Contains(c.TicketId));
    }

    private async Task EnsureSystemUserAsync(CancellationToken ct)
    {
        if (_systemUserReady)
        {
            return;
        }

        // Normally created at startup; this covers a database that was migrated some other way.
        await SystemUserSeeder.EnsureAsync(services, ct);
        _systemUserReady = true;
    }

    /// <summary>The automatic internal note, e.g. "SLA breached: first response was due 14:00. Priority raised from P3 Medium to P2 High."</summary>
    internal static string BreachNote(
        ClockKind clock, DateTimeOffset dueAt, Priority before, Priority after, TimeZoneInfo zone, DateTimeOffset now)
    {
        var what = clock == ClockKind.FirstResponse ? "first response" : "resolution";
        var priority = after == before
            ? $"Priority is already {before.Label()}, so it stays there."
            : $"Priority raised from {before.Label()} to {after.Label()}.";
        return $"SLA breached: {what} was due {When(dueAt, zone, now)}. {priority}";
    }

    /// <summary>"14:00" on the same local day as <paramref name="now"/>, otherwise "14:00 on 15 Dec" (plus the year if it differs).</summary>
    private static string When(DateTimeOffset at, TimeZoneInfo zone, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone);
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (local.Date == today.Date)
        {
            return time;
        }

        var dateFormat = local.Year == today.Year ? "d MMM" : "d MMM yyyy";
        return $"{time} on {local.ToString(dateFormat, CultureInfo.InvariantCulture)}";
    }

    private static bool IsDuplicateEscalation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, TableName: "escalations" };

    /// <summary>Deadlocks and lock timeouts with a request working on the same ticket: try again next sweep.</summary>
    private static bool IsLockClash(Exception ex)
    {
        var postgres = ex as PostgresException ?? ex.InnerException as PostgresException;
        return postgres?.SqlState is PostgresErrorCodes.DeadlockDetected
            or PostgresErrorCodes.SerializationFailure
            or PostgresErrorCodes.LockNotAvailable;
    }

    private readonly record struct ClockKey(int TicketId, ClockKind Kind);

    private enum BreachOutcome { Skipped, Escalated, Raised, Deferred }

    private sealed class Tally
    {
        public int AtRisk;
        public int Breached;
        public int PriorityRaised;
        public int Deferred;
    }
}

/// <summary>
/// Runs <see cref="SlaSweep"/> every <c>Sla:Sweep:IntervalSeconds</c> (default 60). Turn it off with
/// <c>Sla:Sweep:Enabled=false</c> (the tests do, and call <see cref="SlaSweep.RunOnceAsync"/> themselves).
/// </summary>
public sealed class SlaSweepService(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<SlaSweepService> logger) : BackgroundService
{
    public const int DefaultIntervalSeconds = 60;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Sla:Sweep:Enabled", defaultValue: true))
        {
            return;
        }

        var seconds = configuration.GetValue("Sla:Sweep:IntervalSeconds", DefaultIntervalSeconds);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds >= 1 ? seconds : DefaultIntervalSeconds), time);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<SlaSweep>().RunOnceAsync(time.GetUtcNow(), stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // A failed run (e.g. database briefly down) mustn't take the API down; the next tick tries again.
                logger.LogWarning(ex, "SLA sweep failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
