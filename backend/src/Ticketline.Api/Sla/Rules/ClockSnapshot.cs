namespace Ticketline.Api.Sla.Rules;

/// <summary>
/// One SLA clock at a moment in time (first response or resolution). Immutable: every rule in
/// <see cref="SlaClockRules"/> returns a new snapshot. It mirrors the <c>sla_clocks</c> columns, so the
/// persistence layer can copy fields across one to one.
/// </summary>
/// <param name="TargetMinutes">How long the clock may count: business minutes, or wall-clock minutes for a 24/7 clock.</param>
/// <param name="AccumulatedMinutes">Time already counted before <paramref name="RunningSince"/> (pauses keep it).</param>
/// <param name="RunningSince">When the clock last started counting; null while paused, stopped or met.</param>
/// <param name="DueAt">When the target runs out if the clock keeps running; null unless running.</param>
/// <param name="AtRiskAt">When <paramref name="AtRiskPercent"/> of the target is used up; null unless running.</param>
/// <param name="BreachedAt">When the target ran out. Stamped at the due time, not when the breach was noticed. Never cleared.</param>
/// <param name="MetAt">When the clock was met (first public agent reply, or resolution); the clock stops for good.</param>
/// <param name="UsesBusinessHours">Count only working hours (true) or around the clock (false).</param>
/// <param name="AtRiskPercent">Share of the target after which the clock is "at risk" (75 by default).</param>
public sealed record ClockSnapshot(
    int TargetMinutes,
    double AccumulatedMinutes,
    DateTimeOffset? RunningSince,
    DateTimeOffset? DueAt,
    DateTimeOffset? AtRiskAt,
    DateTimeOffset? BreachedAt,
    DateTimeOffset? MetAt,
    bool UsesBusinessHours,
    int AtRiskPercent);

/// <summary>
/// What a clock looks like to people. A breached clock stays <see cref="Breached"/> while it is still running
/// or paused (it can still be met late); once met it is <see cref="Met"/>, and <see cref="ClockSnapshot.BreachedAt"/>
/// says whether it was met late.
/// </summary>
public enum ClockState
{
    Running,

    /// <summary>Not counting: paused while the ticket is Pending, or frozen because the ticket was closed unmet.</summary>
    Paused,

    Met,
    Breached,
}

/// <summary>A clock's target, taken from the SLA policy for the ticket's priority.</summary>
public sealed record ClockTarget(int TargetMinutes, bool UsesBusinessHours, int AtRiskPercent);
