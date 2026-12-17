using Ticketline.Api.Tickets;

namespace Ticketline.Api.Sla;

/// <summary>An SLA clock's state as people see it, worked out for the moment of the request.</summary>
public enum SlaState
{
    /// <summary>Counting, and less than the at-risk share of the target used.</summary>
    Running,

    /// <summary>Counting, past the at-risk share (75% by default) but not yet due.</summary>
    AtRisk,

    /// <summary>Not counting while the ticket waits on the requester (Pending). Resumes when they reply.</summary>
    Paused,

    /// <summary>The due time passed without the clock being met. Stays breached while it's still open.</summary>
    Breached,

    /// <summary>Done: first public reply sent, or ticket resolved. <c>breachedAt</c> says whether it was late.</summary>
    Met,

    /// <summary>
    /// Frozen for good without being met: the ticket was closed, or resolved before anyone replied.
    /// <c>breachedAt</c> says whether it had already breached.
    /// </summary>
    Stopped,
}

/// <summary>
/// One SLA clock in an API response. Staff see only <see cref="State"/> (never AtRisk or Breached) and
/// <see cref="DueAt"/>; the other fields are null for them.
/// </summary>
/// <param name="DueAt">When the target runs out. Null while paused or stopped; kept once met or breached.</param>
/// <param name="TargetMinutes">The target in minutes: business minutes, or wall-clock minutes when <paramref name="UsesBusinessHours"/> is false.</param>
public sealed record SlaClockView(
    SlaState State,
    DateTimeOffset? DueAt,
    DateTimeOffset? MetAt,
    DateTimeOffset? BreachedAt,
    int? TargetMinutes,
    bool? UsesBusinessHours);

/// <summary>A ticket's two SLA clocks. Either is null when it doesn't exist (or, for staff, isn't shown).</summary>
public sealed record TicketSla(SlaClockView? FirstResponse, SlaClockView? Resolution)
{
    public static readonly TicketSla None = new(null, null);
}

public static class SlaViews
{
    /// <summary>The clocks for one ticket as <paramref name="viewerIsAgent"/> may see them.</summary>
    public static TicketSla For(
        IEnumerable<SlaClock> clocks, TicketStatus ticketStatus, DateTimeOffset now, bool viewerIsAgent)
    {
        SlaClock? firstResponse = null, resolution = null;
        foreach (var clock in clocks)
        {
            if (clock.Kind == ClockKind.FirstResponse) firstResponse = clock;
            else resolution = clock;
        }

        return viewerIsAgent
            ? new TicketSla(ForAgent(firstResponse, ticketStatus, now), ForAgent(resolution, ticketStatus, now))
            : new TicketSla(null, ForStaff(resolution, ticketStatus, now));
    }

    public static SlaState StateOf(SlaClock clock, TicketStatus ticketStatus, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (clock.MetAt is not null)
        {
            return SlaState.Met;
        }

        if (clock.RunningSince is null && ticketStatus is TicketStatus.Closed or TicketStatus.Resolved)
        {
            // Frozen for good unless the ticket is reopened (closed, or resolved before anyone replied).
            // A breach before that still shows in breachedAt, like a clock met late.
            return SlaState.Stopped;
        }

        if (clock.BreachedAt is not null || (clock.RunningSince is not null && clock.DueAt is { } due && now >= due))
        {
            return SlaState.Breached;
        }

        if (clock.RunningSince is null)
        {
            return SlaState.Paused;
        }

        return clock.AtRiskAt is { } atRisk && now >= atRisk ? SlaState.AtRisk : SlaState.Running;
    }

    private static SlaClockView? ForAgent(SlaClock? clock, TicketStatus ticketStatus, DateTimeOffset now)
    {
        if (clock is null)
        {
            return null;
        }

        var state = StateOf(clock, ticketStatus, now);
        // Between the due time and the sweep's next run the breach isn't stamped yet; it will be stamped at the due
        // time, so report that now rather than a breached clock with no breach time.
        var breachedAt = clock.BreachedAt ?? (state == SlaState.Breached ? clock.DueAt : null);
        return new SlaClockView(state, clock.DueAt, clock.MetAt, breachedAt, clock.TargetMinutes, clock.UsesBusinessHours);
    }

    /// <summary>"We aim to fix this by …": the due time while it's counting, and no internal flags.</summary>
    private static SlaClockView? ForStaff(SlaClock? clock, TicketStatus ticketStatus, DateTimeOffset now)
    {
        if (clock is null)
        {
            return null;
        }

        var state = StateOf(clock, ticketStatus, now) switch
        {
            SlaState.AtRisk => SlaState.Running,
            // Overdue but still being worked on reads as Running (the due date says the rest); a breach the
            // ticket has since moved past reads as whatever the clock is doing now.
            SlaState.Breached when clock.RunningSince is not null => SlaState.Running,
            SlaState.Breached => ticketStatus is TicketStatus.Closed or TicketStatus.Resolved ? SlaState.Stopped : SlaState.Paused,
            var other => other,
        };

        return new SlaClockView(state, state == SlaState.Running ? clock.DueAt : null, null, null, null, null);
    }
}
