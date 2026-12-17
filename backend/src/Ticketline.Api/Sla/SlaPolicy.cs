using Ticketline.Api.Tickets;

namespace Ticketline.Api.Sla;

/// <summary>
/// SLA targets for one priority. Targets are in minutes: business minutes when
/// <see cref="UsesBusinessHours"/> is on (the default), otherwise wall-clock minutes (24/7).
/// Edits apply to clocks started afterwards, not to clocks already running.
/// </summary>
public sealed class SlaPolicy
{
    public Priority Priority { get; set; }

    public int FirstResponseMinutes { get; set; }

    public int ResolutionMinutes { get; set; }

    /// <summary>Count only working hours (true) or around the clock (false). Set per priority by admins.</summary>
    public bool UsesBusinessHours { get; set; } = true;

    /// <summary>A clock is "at risk" once this share of its target has elapsed.</summary>
    public int AtRiskPercent { get; set; } = 75;

    /// <summary>The target, in minutes, for one kind of clock.</summary>
    public int TargetFor(ClockKind kind) => kind switch
    {
        ClockKind.FirstResponse => FirstResponseMinutes,
        ClockKind.Resolution => ResolutionMinutes,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of SLA clock."),
    };
}
