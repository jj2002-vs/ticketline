using Ticketline.Api.Tickets;

namespace Ticketline.Api.Sla.Rules;

/// <summary>What happens to one SLA clock when something happens to its ticket.</summary>
public enum ClockAction
{
    None,
    Start,
    Pause,
    Resume,
    Meet,

    /// <summary>Un-meet and resume with the time already counted (a Resolved ticket reopened).</summary>
    Reopen,

    /// <summary>Freeze without meeting (the ticket was resolved or closed before this clock was met).</summary>
    Stop,

    /// <summary>Swap in the new priority's target, keeping the time already counted.</summary>
    ChangeTarget,
}

/// <summary>The action for each of a ticket's two clocks.</summary>
public readonly record struct ClockActions(ClockAction FirstResponse, ClockAction Resolution)
{
    public static readonly ClockActions Nothing = new(ClockAction.None, ClockAction.None);
}

public enum SlaEventKind
{
    TicketCreated,
    PublicAgentReply,
    InternalNote,
    StaffReply,
    StatusChanged,
    PriorityChanged,
}

/// <summary>Something that happened to a ticket that SLA clocks care about.</summary>
public readonly record struct SlaEvent(SlaEventKind Kind, TicketStatus? From = null, TicketStatus? To = null)
{
    public static SlaEvent TicketCreated => new(SlaEventKind.TicketCreated);

    /// <summary>An agent or admin posted a reply the requester can see.</summary>
    public static SlaEvent PublicAgentReply => new(SlaEventKind.PublicAgentReply);

    public static SlaEvent InternalNote => new(SlaEventKind.InternalNote);

    /// <summary>The requester replied. If that reopens a Pending ticket, report the status change separately.</summary>
    public static SlaEvent StaffReply => new(SlaEventKind.StaffReply);

    public static SlaEvent PriorityChanged => new(SlaEventKind.PriorityChanged);

    public static SlaEvent StatusChanged(TicketStatus from, TicketStatus to) => new(SlaEventKind.StatusChanged, from, to);

    public static SlaEvent Reopened => StatusChanged(TicketStatus.Resolved, TicketStatus.Open);

    public static SlaEvent Closed(TicketStatus from) => StatusChanged(from, TicketStatus.Closed);
}

/// <summary>
/// Maps ticket events to clock actions, following the SLA decisions:
/// <list type="bullet">
/// <item>Both clocks start when a ticket is raised.</item>
/// <item>First response is met only by the first public agent reply; internal notes and staff replies don't count.</item>
/// <item>Pending pauses the resolution clock only; the first-response clock keeps running.</item>
/// <item>Resolving meets the resolution clock and stops an unmet first-response clock, so it can't breach after the fix.</item>
/// <item>Reopening resumes both with the time already counted.</item>
/// <item>Closing stops whatever is still counting; a met clock stays met.</item>
/// <item>A priority change swaps both targets, keeping the time already counted.</item>
/// </list>
/// </summary>
public static class SlaTransitions
{
    public static ClockActions For(SlaEvent evt) => evt.Kind switch
    {
        SlaEventKind.TicketCreated => new(ClockAction.Start, ClockAction.Start),
        SlaEventKind.PublicAgentReply => new(ClockAction.Meet, ClockAction.None),
        SlaEventKind.InternalNote or SlaEventKind.StaffReply => ClockActions.Nothing,
        SlaEventKind.PriorityChanged => new(ClockAction.ChangeTarget, ClockAction.ChangeTarget),
        SlaEventKind.StatusChanged => ForStatusChange(
            evt.From ?? throw new ArgumentException("A status change needs the old status.", nameof(evt)),
            evt.To ?? throw new ArgumentException("A status change needs the new status.", nameof(evt))),
        _ => throw new ArgumentOutOfRangeException(nameof(evt), evt.Kind, "Unknown SLA event."),
    };

    /// <summary>
    /// Applies one action to one clock. <see cref="ClockAction.Start"/> creates the clock from <paramref name="target"/>
    /// (and leaves an existing clock alone); other actions on a missing clock return null, for tickets that predate SLAs.
    /// <see cref="ClockAction.ChangeTarget"/> takes <paramref name="target"/>'s minutes, hours mode and at-risk share.
    /// </summary>
    public static ClockSnapshot? Apply(
        ClockSnapshot? clock, ClockAction action, DateTimeOffset now, WorkingCalendar calendar, ClockTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (action == ClockAction.None)
        {
            return clock;
        }

        if (action == ClockAction.Start)
        {
            return clock ?? SlaClockRules.Start(target.TargetMinutes, target.UsesBusinessHours, target.AtRiskPercent, now, calendar);
        }

        if (clock is null)
        {
            return null;
        }

        return action switch
        {
            ClockAction.Pause => SlaClockRules.Pause(clock, now, calendar),
            ClockAction.Resume => SlaClockRules.Resume(clock, now, calendar),
            ClockAction.Meet => SlaClockRules.Meet(clock, now, calendar),
            ClockAction.Reopen => SlaClockRules.Reopen(clock, now, calendar),
            ClockAction.Stop => SlaClockRules.Stop(clock, now, calendar),
            ClockAction.ChangeTarget => SlaClockRules.ChangeTarget(clock, target, now, calendar),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown clock action."),
        };
    }

    private static ClockActions ForStatusChange(TicketStatus from, TicketStatus to)
    {
        if (from == to)
        {
            return ClockActions.Nothing;
        }

        return (from, to) switch
        {
            (TicketStatus.Resolved, TicketStatus.Open) => new(ClockAction.Resume, ClockAction.Reopen),
            (_, TicketStatus.Resolved) => new(ClockAction.Stop, ClockAction.Meet),
            (_, TicketStatus.Pending) => new(ClockAction.None, ClockAction.Pause),
            (TicketStatus.Pending, TicketStatus.Open) => new(ClockAction.None, ClockAction.Resume),
            (_, TicketStatus.Closed) => new(ClockAction.Stop, ClockAction.Stop),
            _ => ClockActions.Nothing, // New → Open: both clocks just keep running
        };
    }
}
