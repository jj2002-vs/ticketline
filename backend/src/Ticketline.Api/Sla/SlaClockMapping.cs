using Ticketline.Api.Sla.Rules;

namespace Ticketline.Api.Sla;

/// <summary>
/// Copies SLA clocks between the database row (<see cref="SlaClock"/>) and the rules' immutable
/// <see cref="ClockSnapshot"/>. The only place the two shapes meet, so a new column only needs adding here.
/// </summary>
public static class SlaClockMapping
{
    /// <summary>
    /// The rules' view of a stored clock. The at-risk share isn't stored per clock, so it comes from the policy
    /// that applies now; it only matters when the clock next starts running (resume, reopen or a target change).
    /// </summary>
    public static ClockSnapshot ToSnapshot(this SlaClock clock, int atRiskPercent)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return new ClockSnapshot(
            clock.TargetMinutes,
            clock.AccumulatedMinutes,
            clock.RunningSince,
            clock.DueAt,
            clock.AtRiskAt,
            clock.BreachedAt,
            clock.MetAt,
            clock.UsesBusinessHours,
            atRiskPercent);
    }

    /// <summary>Writes a snapshot back onto the stored clock (EF then saves only the columns that changed).</summary>
    public static void CopyFrom(this SlaClock clock, ClockSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(snapshot);
        clock.TargetMinutes = snapshot.TargetMinutes;
        clock.AccumulatedMinutes = snapshot.AccumulatedMinutes;
        clock.RunningSince = snapshot.RunningSince;
        clock.DueAt = snapshot.DueAt;
        clock.AtRiskAt = snapshot.AtRiskAt;
        clock.BreachedAt = snapshot.BreachedAt;
        clock.MetAt = snapshot.MetAt;
        clock.UsesBusinessHours = snapshot.UsesBusinessHours;
    }
}
