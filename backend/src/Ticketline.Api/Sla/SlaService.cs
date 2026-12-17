using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Ticketline.Api.Data;
using Ticketline.Api.Sla.Rules;
using Ticketline.Api.Tickets;

namespace Ticketline.Api.Sla;

/// <summary>
/// Moves a ticket's SLA clocks when something happens to the ticket. Endpoints never edit clocks themselves;
/// they call one of these methods next to the change they make.
/// </summary>
/// <remarks>
/// <para>
/// Every method works in the caller's <see cref="TicketlineDbContext"/> and never saves: the clock changes are saved
/// by the caller's own <c>SaveChangesAsync</c>, in the same transaction as the ticket change, so they can't drift apart
/// and an edit conflict (409) on the ticket throws the clock changes away with it.
/// </para>
/// <para>
/// The ticket must be tracked by that context. It may be unsaved (a new ticket): the clocks are linked through their
/// navigation and get the ticket's ID when both are saved.
/// </para>
/// <para>
/// Lock order: for a saved ticket, the first method that actually moves a clock locks the ticket row
/// (<c>SELECT … FOR UPDATE</c>) before it reads the clocks, the same order the SLA sweep uses (ticket, then clocks), so
/// the two can't deadlock and the sweep can't change the clocks between our read and our save. That lock only lasts
/// inside a transaction, so callers moving a saved ticket's clocks must have one open; the service refuses otherwise.
/// Events that move nothing (e.g. New → Open) return before any of this.
/// </para>
/// <para>
/// Targets come from the SLA policy for the ticket's priority at the moment of the event, and time is counted on the
/// working calendar of the ticket's team (<see cref="ISlaCalendars"/>).
/// </para>
/// </remarks>
public sealed class SlaService(TicketlineDbContext db, ISlaCalendars calendars)
{
    private readonly Dictionary<Priority, SlaPolicy> _policies = [];
    private readonly HashSet<int> _lockedTicketIds = [];
    private IDbContextTransaction? _lockTransaction;

    /// <summary>Starts both clocks from the moment the ticket was raised (<see cref="Ticket.CreatedAt"/>).</summary>
    public Task OnCreatedAsync(Ticket ticket, CancellationToken ct = default) =>
        ApplyAsync(ticket, SlaEvent.TicketCreated, ticket.CreatedAt, ct);

    /// <summary>
    /// An agent or admin posted a reply the requester can see: the first-response clock is met (once; later replies
    /// change nothing). Internal notes must not call this.
    /// </summary>
    /// <remarks>
    /// The ticket row is deliberately left alone, so a reply never changes the ticket's version and never causes an
    /// edit conflict (the reply-then-Pending flow relies on that). The met clock is the record of the first response.
    /// </remarks>
    public Task OnPublicAgentReplyAsync(Ticket ticket, DateTimeOffset at, CancellationToken ct = default) =>
        ApplyAsync(ticket, SlaEvent.PublicAgentReply, at, ct);

    /// <summary>
    /// The ticket moved from <paramref name="from"/> to <paramref name="to"/>. Pending pauses resolution only, Pending →
    /// Open resumes it, Resolved meets it (and stops an unanswered first response), Resolved → Open reopens with the
    /// time already counted, Closed stops whatever is still counting. Other moves (New → Open) change nothing.
    /// </summary>
    public Task OnStatusChangedAsync(
        Ticket ticket, TicketStatus from, TicketStatus to, DateTimeOffset at, CancellationToken ct = default) =>
        ApplyAsync(ticket, SlaEvent.StatusChanged(from, to), at, ct);

    /// <summary>Moves the ticket with <see cref="Ticket.MoveTo"/> and then updates its clocks. Use this for every status change.</summary>
    public async Task MoveAsync(
        Ticket ticket, TicketStatus to, string? resolution, DateTimeOffset at, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        var from = ticket.Status;
        ticket.MoveTo(to, resolution, at);
        await OnStatusChangedAsync(ticket, from, to, at, ct);
    }

    /// <summary>
    /// The priority changed (impact or urgency edited): running and paused clocks take the new priority's policy
    /// (target, working hours or 24/7, and at-risk share) and keep the time already counted. A clock already past its
    /// new target breaches at once. Met clocks don't change.
    /// </summary>
    public Task OnPriorityChangedAsync(Ticket ticket, DateTimeOffset at, CancellationToken ct = default) =>
        ApplyAsync(ticket, SlaEvent.PriorityChanged, at, ct);

    /// <summary>
    /// The ticket moved to another team's queue. Targets don't change, but running clocks now count on the new team's
    /// calendar: time so far is banked on the old team's hours and the due time is worked out on the new team's.
    /// That includes running clocks that have already breached, so their time before the move stays counted on the
    /// old team's hours. Paused, met and stopped clocks have nothing to recount and are left as they are.
    /// </summary>
    public async Task OnTeamChangedAsync(
        Ticket ticket, int? previousTeamId, DateTimeOffset at, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        var before = await calendars.ForTeamAsync(previousTeamId, ct);
        var after = await calendars.ForTeamAsync(ticket.TeamId, ct);
        if (ReferenceEquals(before, after))
        {
            return; // same calendar: nothing to recompute
        }

        await LockTicketRowAsync(ticket, ct);
        foreach (var clock in await ClocksOfAsync(ticket, ct))
        {
            var snapshot = SlaClockRules.MarkBreachedIfDue(clock.ToSnapshot(), at);
            if (snapshot.MetAt is null && snapshot.RunningSince is not null)
            {
                snapshot = SlaClockRules.Resume(SlaClockRules.Pause(snapshot, at, before), at, after);
            }
            clock.CopyFrom(snapshot);
        }
    }

    private async Task ApplyAsync(Ticket ticket, SlaEvent evt, DateTimeOffset at, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        var actions = SlaTransitions.For(evt);
        if (actions == ClockActions.Nothing)
        {
            return;
        }

        if (db.Entry(ticket).State == EntityState.Detached)
        {
            throw new InvalidOperationException("SLA clocks can only move for a ticket this context is tracking.");
        }

        await LockTicketRowAsync(ticket, ct);
        var clocks = await ClocksOfAsync(ticket, ct);
        var calendar = await calendars.ForTeamAsync(ticket.TeamId, ct);
        var policy = await PolicyAsync(ticket.Priority, ct);

        Apply(ClockKind.FirstResponse, actions.FirstResponse, policy.FirstResponseMinutes);
        Apply(ClockKind.Resolution, actions.Resolution, policy.ResolutionMinutes);

        void Apply(ClockKind kind, ClockAction action, int targetMinutes)
        {
            if (action == ClockAction.None)
            {
                return;
            }

            var stored = clocks.Find(c => c.Kind == kind);
            var target = new ClockTarget(targetMinutes, policy.UsesBusinessHours, policy.AtRiskPercent);
            var next = SlaTransitions.Apply(stored?.ToSnapshot(), action, at, calendar, target);
            if (next is null)
            {
                return; // a ticket from before SLAs, with no clock to move
            }

            if (stored is null)
            {
                stored = SlaClock.For(ticket, kind);
                db.SlaClocks.Add(stored);
                clocks.Add(stored);
            }
            stored.CopyFrom(next);
        }
    }

    /// <summary>
    /// Locks a saved ticket's row for the rest of the caller's transaction (once per ticket per transaction).
    /// An unsaved ticket needs no lock: nobody else can see it yet.
    /// </summary>
    private async Task LockTicketRowAsync(Ticket ticket, CancellationToken ct)
    {
        if (!IsSaved(ticket))
        {
            return;
        }

        var transaction = db.Database.CurrentTransaction ?? throw new InvalidOperationException(
            "Moving a saved ticket's SLA clocks needs an open transaction, so the ticket row is locked before the clocks.");
        if (!ReferenceEquals(transaction, _lockTransaction))
        {
            _lockTransaction = transaction;
            _lockedTicketIds.Clear();
        }

        if (_lockedTicketIds.Add(ticket.Id))
        {
            await db.LockTicketRowAsync(ticket.Id, ct);
        }
    }

    private bool IsSaved(Ticket ticket) => ticket.Id != 0 && db.Entry(ticket).State != EntityState.Added;

    /// <summary>The ticket's clocks, tracked: ones already in the context (possibly unsaved) plus any stored ones.</summary>
    private async Task<List<SlaClock>> ClocksOfAsync(Ticket ticket, CancellationToken ct)
    {
        var persisted = IsSaved(ticket);
        var clocks = db.ChangeTracker.Entries<SlaClock>()
            .Where(e => e.State is not (EntityState.Deleted or EntityState.Detached))
            .Select(e => e.Entity)
            .Where(c => ReferenceEquals(c.Ticket, ticket) || (persisted && c.TicketId == ticket.Id))
            .ToList();

        if (persisted && clocks.Count < 2)
        {
            foreach (var clock in await db.SlaClocks.Where(c => c.TicketId == ticket.Id).ToListAsync(ct))
            {
                if (!clocks.Contains(clock))
                {
                    clocks.Add(clock);
                }
            }
        }

        return clocks;
    }

    private async Task<SlaPolicy> PolicyAsync(Priority priority, CancellationToken ct)
    {
        if (!_policies.TryGetValue(priority, out var policy))
        {
            policy = await db.SlaPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.Priority == priority, ct)
                ?? throw new InvalidOperationException($"There's no SLA policy for {priority}.");
            _policies[priority] = policy;
        }
        return policy;
    }
}
