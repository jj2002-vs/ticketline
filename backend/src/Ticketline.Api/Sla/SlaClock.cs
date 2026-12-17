using Ticketline.Api.Tickets;

namespace Ticketline.Api.Sla;

public enum ClockKind
{
    /// <summary>Met by the first public agent reply (never by an internal note).</summary>
    FirstResponse,

    /// <summary>Met when the ticket is resolved; paused while it's Pending.</summary>
    Resolution,
}

/// <summary>
/// One SLA stopwatch for one ticket. Time is stored as minutes used so far plus, while running,
/// the moment it last started, so a pause or a missed sweep never loses time.
/// All instants are UTC.
/// </summary>
public sealed class SlaClock
{
    public int TicketId { get; set; }
    public Ticket Ticket { get; private set; } = null!;

    public ClockKind Kind { get; set; }

    /// <summary>The target in minutes, copied from the policy when the clock started (or the priority changed).</summary>
    public int TargetMinutes { get; set; }

    /// <summary>Minutes used up to <see cref="RunningSince"/> (business or wall-clock, as <see cref="UsesBusinessHours"/> says).</summary>
    public double AccumulatedMinutes { get; set; }

    /// <summary>When the clock last started running; null while paused, met or stopped.</summary>
    public DateTimeOffset? RunningSince { get; set; }

    /// <summary>When the target runs out if nothing pauses the clock. Recomputed on every change.</summary>
    public DateTimeOffset? DueAt { get; set; }

    /// <summary>
    /// When the clock crosses its at-risk threshold (the policy's percentage of the target). Recomputed with
    /// <see cref="DueAt"/>; the at-risk event itself is recorded as an <see cref="Escalation"/>.
    /// </summary>
    public DateTimeOffset? AtRiskAt { get; set; }

    /// <summary>Stamped once, at the due time (not when the sweep noticed). Kept even if the ticket is later resolved.</summary>
    public DateTimeOffset? BreachedAt { get; set; }

    public DateTimeOffset? MetAt { get; set; }

    public bool UsesBusinessHours { get; set; } = true;

    /// <summary>
    /// Share of the target after which the clock is at risk, copied from the policy with the target (when the clock
    /// started or the priority changed), so a later edit to the policy only affects new clocks.
    /// </summary>
    public int AtRiskPercent { get; set; } = 75;

    /// <summary>
    /// A new, empty clock for <paramref name="ticket"/>. Linked through the navigation, so it also works for a ticket
    /// that hasn't been saved yet (EF fills in the ticket's ID when both are saved together).
    /// </summary>
    public static SlaClock For(Ticket ticket, ClockKind kind)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        return new SlaClock { Ticket = ticket, TicketId = ticket.Id, Kind = kind };
    }
}
