namespace Ticketline.Api.Sla.Rules;

/// <summary>
/// How an SLA clock counts, pauses, meets and breaches. Pure functions over <see cref="ClockSnapshot"/>:
/// no database, no system clock. Business-hours clocks count with <see cref="BusinessTime"/>; 24/7 clocks
/// use plain UTC arithmetic, so 23- and 25-hour clock-change days come out right by themselves.
/// </summary>
/// <remarks>
/// Rules worth knowing:
/// <list type="bullet">
/// <item>Breaches are stamped at the due time, even when noticed later (a sweep that was down, a pause or a meet after the due time).</item>
/// <item>A breach is permanent: lowering the target later doesn't clear it.</item>
/// <item>Meeting is final for that clock; meeting again changes nothing. <see cref="Reopen"/> is the only way back.</item>
/// <item>A target change keeps the time already counted. If that's already past the new target, the clock breaches at the moment of the change.</item>
/// <item>A clock keeps the hours mode (business or 24/7) it started with; a priority change only swaps the target.</item>
/// </list>
/// </remarks>
public static class SlaClockRules
{
    public static ClockSnapshot Start(
        int targetMinutes, bool usesBusinessHours, int atRiskPercent, DateTimeOffset now, WorkingCalendar calendar)
    {
        ValidateTarget(targetMinutes);
        if (atRiskPercent is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(atRiskPercent), atRiskPercent, "The at-risk point must be between 1 and 100 percent.");
        }
        ArgumentNullException.ThrowIfNull(calendar);

        var stopped = new ClockSnapshot(targetMinutes, 0, null, null, null, null, null, usesBusinessHours, atRiskPercent);
        return Run(stopped, now.ToUniversalTime(), calendar);
    }

    /// <summary>Stops counting and banks the time counted so far. Does nothing to a clock that isn't running.</summary>
    public static ClockSnapshot Pause(ClockSnapshot clock, DateTimeOffset now, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (clock.MetAt is not null || clock.RunningSince is not { } since)
        {
            return clock;
        }

        var at = now.ToUniversalTime();
        return MarkBreachedIfDue(clock, at) with
        {
            AccumulatedMinutes = Minutes(Ticks(clock.AccumulatedMinutes) + CountedTicks(clock, since, at, calendar)),
            RunningSince = null,
            DueAt = null,
            AtRiskAt = null,
        };
    }

    /// <summary>Starts counting again from the time left. Does nothing to a running or met clock.</summary>
    public static ClockSnapshot Resume(ClockSnapshot clock, DateTimeOffset now, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (clock.MetAt is not null || clock.RunningSince is not null)
        {
            return clock;
        }

        var at = now.ToUniversalTime();
        return MarkBreachedIfDue(Run(clock, at, calendar), at);
    }

    /// <summary>Marks the clock met and stops it for good. Meeting a met clock changes nothing.</summary>
    public static ClockSnapshot Meet(ClockSnapshot clock, DateTimeOffset now, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (clock.MetAt is not null)
        {
            return clock;
        }

        var at = now.ToUniversalTime();
        // DueAt and AtRiskAt stay as they were, so the history still shows what the clock was aiming for.
        return MarkBreachedIfDue(clock, at) with
        {
            AccumulatedMinutes = ElapsedMinutes(clock, at, calendar),
            RunningSince = null,
            MetAt = at,
        };
    }

    /// <summary>
    /// Freezes a clock without meeting it (the ticket was closed before this clock was met). It keeps its time and
    /// any breach, and can't breach afterwards. A stopped clock reads as <see cref="ClockState.Paused"/>; the ticket's
    /// Closed status says it won't resume.
    /// </summary>
    public static ClockSnapshot Stop(ClockSnapshot clock, DateTimeOffset now, WorkingCalendar calendar) =>
        Pause(clock, now, calendar);

    /// <summary>
    /// Un-meets a clock and resumes it with the time already counted (a Resolved ticket reopened). For a clock
    /// that wasn't met, this is the same as <see cref="Resume"/>.
    /// </summary>
    public static ClockSnapshot Reopen(ClockSnapshot clock, DateTimeOffset now, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var unmet = clock.MetAt is null ? clock : clock with { MetAt = null, RunningSince = null, DueAt = null, AtRiskAt = null };
        return Resume(unmet, now, calendar);
    }

    /// <summary>
    /// Swaps the target after a priority change: the new policy's minutes, hours mode and at-risk share, keeping the
    /// time already counted. Time up to <paramref name="now"/> is banked the old way (working hours or round the
    /// clock); from then on it counts the new way. Running clocks get a new due time; a clock already past the new
    /// target breaches now. Met clocks don't change.
    /// </summary>
    public static ClockSnapshot ChangeTarget(ClockSnapshot clock, ClockTarget target, DateTimeOffset now, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(target);
        ValidateTarget(target.TargetMinutes);
        if (clock.MetAt is not null)
        {
            return clock;
        }

        var at = now.ToUniversalTime();
        var current = MarkBreachedIfDue(clock, at); // a breach under the old target still counts

        if (current.RunningSince is { } since)
        {
            var banked = current with
            {
                AccumulatedMinutes = Minutes(Ticks(current.AccumulatedMinutes) + CountedTicks(current, since, at, calendar)),
            };
            return MarkBreachedIfDue(Run(Retarget(banked, target), at, calendar), at);
        }

        var paused = Retarget(current, target);
        return paused.BreachedAt is null && Ticks(paused.AccumulatedMinutes) >= TargetTicks(paused)
            ? paused with { BreachedAt = at }
            : paused;
    }

    /// <summary>
    /// <see cref="ChangeTarget(ClockSnapshot, ClockTarget, DateTimeOffset, WorkingCalendar)"/> with a new number of
    /// minutes only, keeping the clock's hours mode and at-risk share.
    /// </summary>
    public static ClockSnapshot ChangeTarget(ClockSnapshot clock, int newTargetMinutes, DateTimeOffset now, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return ChangeTarget(clock, new ClockTarget(newTargetMinutes, clock.UsesBusinessHours, clock.AtRiskPercent), now, calendar);
    }

    private static ClockSnapshot Retarget(ClockSnapshot clock, ClockTarget target) => clock with
    {
        TargetMinutes = target.TargetMinutes,
        UsesBusinessHours = target.UsesBusinessHours,
        AtRiskPercent = target.AtRiskPercent,
    };

    /// <summary>
    /// Stamps a breach if a running clock's due time has passed. The stamp is the due time itself, so a sweep that
    /// was down for an hour still records when the breach really happened. Safe to call repeatedly.
    /// </summary>
    public static ClockSnapshot MarkBreachedIfDue(ClockSnapshot clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return clock.MetAt is null && clock.BreachedAt is null && clock.DueAt is { } due && now >= due
            ? clock with { BreachedAt = due }
            : clock;
    }

    /// <summary>
    /// True once a running clock has used its at-risk share but isn't due yet. Past the due time it's a breach
    /// instead, so a sweep that comes back after downtime raises the breach, not a stale at-risk warning.
    /// </summary>
    public static bool IsAtRiskDue(ClockSnapshot clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return clock.MetAt is null
            && clock.BreachedAt is null
            && clock.RunningSince is not null
            && clock.AtRiskAt is { } atRisk && now >= atRisk
            && (clock.DueAt is not { } due || now < due);
    }

    public static ClockState StateOf(ClockSnapshot clock, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (clock.MetAt is not null)
        {
            return ClockState.Met;
        }

        if (clock.BreachedAt is not null || (clock.DueAt is { } due && now >= due))
        {
            return ClockState.Breached;
        }

        return clock.RunningSince is null ? ClockState.Paused : ClockState.Running;
    }

    /// <summary>Time left before the target runs out; negative once overdue. Fixed once the clock is met.</summary>
    public static TimeSpan Remaining(ClockSnapshot clock, DateTimeOffset now, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var elapsed = clock.MetAt is null ? ElapsedTicks(clock, now.ToUniversalTime(), calendar) : Ticks(clock.AccumulatedMinutes);
        return TimeSpan.FromTicks(TargetTicks(clock) - elapsed);
    }

    /// <summary>All the time counted so far, including the current run.</summary>
    public static double ElapsedMinutes(ClockSnapshot clock, DateTimeOffset now, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return clock.RunningSince is null ? clock.AccumulatedMinutes : Minutes(ElapsedTicks(clock, now.ToUniversalTime(), calendar));
    }

    /// <summary>Starts counting at <paramref name="now"/> and works out the due and at-risk times from what's left.</summary>
    private static ClockSnapshot Run(ClockSnapshot clock, DateTimeOffset now, WorkingCalendar calendar)
    {
        var used = Ticks(clock.AccumulatedMinutes);
        var target = TargetTicks(clock);
        // A minute is 600,000,000 ticks, so a whole percentage of whole minutes is always a whole number of ticks.
        var atRisk = target / 100 * clock.AtRiskPercent;
        return clock with
        {
            RunningSince = now,
            DueAt = AddCounted(clock, now, target - used, calendar),
            AtRiskAt = AddCounted(clock, now, atRisk - used, calendar),
        };
    }

    /// <summary>The instant <paramref name="ticks"/> of counted time after <paramref name="from"/>; <paramref name="from"/> itself if none are left.</summary>
    private static DateTimeOffset AddCounted(ClockSnapshot clock, DateTimeOffset from, long ticks, WorkingCalendar calendar)
    {
        if (ticks <= 0)
        {
            return from;
        }

        var span = TimeSpan.FromTicks(ticks);
        return clock.UsesBusinessHours ? BusinessTime.Add(calendar, from, span) : from + span;
    }

    private static long ElapsedTicks(ClockSnapshot clock, DateTimeOffset now, WorkingCalendar calendar) =>
        Ticks(clock.AccumulatedMinutes) + (clock.RunningSince is { } since ? CountedTicks(clock, since, now, calendar) : 0);

    private static long CountedTicks(ClockSnapshot clock, DateTimeOffset from, DateTimeOffset to, WorkingCalendar calendar)
    {
        if (to <= from)
        {
            return 0;
        }

        return clock.UsesBusinessHours
            ? BusinessTime.Between(calendar, from, to).Ticks
            : (to - from).Ticks;
    }

    private static long TargetTicks(ClockSnapshot clock) => clock.TargetMinutes * TimeSpan.TicksPerMinute;

    // Time used is stored in minutes (a double, like the sla_clocks column) but counted in ticks. Sums are done in
    // whole ticks and converted once, so rounding can't build up over many pauses, and due times land to the tick
    // (TimeSpan.FromMinutes would truncate 39.99999999998 minutes to a tick early).
    private static long Ticks(double minutes) => (long)Math.Round(minutes * TimeSpan.TicksPerMinute);

    private static double Minutes(long ticks) => (double)ticks / TimeSpan.TicksPerMinute;

    private static void ValidateTarget(int targetMinutes)
    {
        if (targetMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetMinutes), targetMinutes, "An SLA target must be at least one minute.");
        }
    }
}
