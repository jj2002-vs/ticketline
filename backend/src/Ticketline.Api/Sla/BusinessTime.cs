namespace Ticketline.Api.Sla;

/// <summary>
/// When work happens: the days and local hours a team works, in its own time zone, minus holidays.
/// Windows are half-open: a calendar open 09:00–17:00 is working at 09:00:00 and not at 17:00:00.
/// </summary>
public sealed record WorkingCalendar(
    TimeZoneInfo TimeZone,
    IReadOnlySet<DayOfWeek> WorkDays,
    TimeOnly Opens,
    TimeOnly Closes,
    IReadOnlySet<DateOnly> Holidays)
{
    public TimeZoneInfo TimeZone { get; init; } = TimeZone ?? throw new ArgumentNullException(nameof(TimeZone));

    public IReadOnlySet<DayOfWeek> WorkDays { get; init; } = WorkDays ?? throw new ArgumentNullException(nameof(WorkDays));

    // Overnight windows (e.g. 22:00–06:00) aren't supported: every window starts and ends on the same local day.
    public TimeOnly Closes { get; init; } = Closes > Opens
        ? Closes
        : throw new ArgumentException("The closing time must be after the opening time.", nameof(Closes));

    public IReadOnlySet<DateOnly> Holidays { get; init; } = Holidays ?? throw new ArgumentNullException(nameof(Holidays));

    /// <summary>Monday to Friday, 09:00–17:00 UK time (GMT in winter, BST in summer).</summary>
    public static WorkingCalendar UkEnglandAndWales(IReadOnlySet<DateOnly> holidays) => new(
        TimeZoneInfo.FindSystemTimeZoneById("Europe/London"),
        new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday },
        new TimeOnly(9, 0),
        new TimeOnly(17, 0),
        holidays);
}

/// <summary>
/// Working-time arithmetic for SLA clocks. Everything goes in and comes out as an instant (returned in UTC);
/// local time is only used to build each day's working window, so clock changes never shift the hours.
/// </summary>
public static class BusinessTime
{
    /// <summary>How far ahead <see cref="Add"/> looks before deciding the calendar or duration is unworkable.</summary>
    private const int MaxDaysScanned = 2 * 366;

    /// <summary>
    /// How much of <see cref="MaxDaysScanned"/> <see cref="Capacity"/> holds back: a month, which is at least three more
    /// of every weekday plus room for a few more holidays than the days it measured happen to have.
    /// </summary>
    private const int CapacityMarginDays = 31;

    /// <summary>
    /// Adds <paramref name="duration"/> of working time to <paramref name="start"/>. Counting begins at the next
    /// opening when <paramref name="start"/> is outside working hours, so a zero duration returns
    /// <paramref name="start"/> itself during working hours and the next opening otherwise. A result that lands
    /// exactly on a closing time stays there (due at 17:00, not 09:00 the next day).
    /// </summary>
    public static DateTimeOffset Add(WorkingCalendar calendar, DateTimeOffset start, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        if (duration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "Working time to add can't be negative.");
        }

        var from = start.ToUniversalTime();
        var remaining = duration;
        var day = LocalDate(calendar, from);

        for (var scanned = 0; scanned < MaxDaysScanned; scanned++, day = day.AddDays(1))
        {
            if (!TryGetWindow(calendar, day, out var windowStart, out var windowEnd) || windowEnd <= from)
            {
                continue;
            }

            var spanStart = windowStart > from ? windowStart : from;
            var span = windowEnd - spanStart;
            if (remaining <= span)
            {
                return spanStart + remaining;
            }

            remaining -= span;
        }

        throw new InvalidOperationException(
            $"Couldn't fit {duration} of working time into the next {MaxDaysScanned} days. "
            + "The calendar may have no working days, or the duration is far too long.");
    }

    /// <summary>
    /// The longest working time a clock starting at <paramref name="from"/> (or later) can be given and still be sure
    /// <see cref="Add"/> finds its due time: the working time in the days <see cref="Add"/> scans, less a month's margin.
    /// SLA settings check every business-hours target against this, so a combination of targets and working hours
    /// that could never fall due is refused when it's saved instead of failing each ticket that meets it.
    /// </summary>
    public static TimeSpan Capacity(WorkingCalendar calendar, DateTimeOffset from) =>
        Between(calendar, from, from.AddDays(MaxDaysScanned - CapacityMarginDays));

    /// <summary>The working time between two instants; zero when <paramref name="to"/> isn't after <paramref name="from"/>.</summary>
    public static TimeSpan Between(WorkingCalendar calendar, DateTimeOffset from, DateTimeOffset to)
    {
        ArgumentNullException.ThrowIfNull(calendar);

        var fromUtc = from.ToUniversalTime();
        var toUtc = to.ToUniversalTime();
        if (toUtc <= fromUtc)
        {
            return TimeSpan.Zero;
        }

        var total = TimeSpan.Zero;
        var lastDay = LocalDate(calendar, toUtc);
        for (var day = LocalDate(calendar, fromUtc); day <= lastDay; day = day.AddDays(1))
        {
            if (!TryGetWindow(calendar, day, out var windowStart, out var windowEnd))
            {
                continue;
            }

            var overlapStart = windowStart > fromUtc ? windowStart : fromUtc;
            var overlapEnd = windowEnd < toUtc ? windowEnd : toUtc;
            if (overlapEnd > overlapStart)
            {
                total += overlapEnd - overlapStart;
            }
        }

        return total;
    }

    /// <summary>True when the instant falls inside a working window, [opening, closing).</summary>
    public static bool IsWorking(WorkingCalendar calendar, DateTimeOffset instant)
    {
        ArgumentNullException.ThrowIfNull(calendar);

        var utc = instant.ToUniversalTime();
        return TryGetWindow(calendar, LocalDate(calendar, utc), out var windowStart, out var windowEnd)
            && utc >= windowStart
            && utc < windowEnd;
    }

    private static DateOnly LocalDate(WorkingCalendar calendar, DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, calendar.TimeZone).DateTime);

    /// <summary>The working window of one local day, as UTC instants, if that day is worked.</summary>
    private static bool TryGetWindow(WorkingCalendar calendar, DateOnly day, out DateTimeOffset start, out DateTimeOffset end)
    {
        if (!calendar.WorkDays.Contains(day.DayOfWeek) || calendar.Holidays.Contains(day))
        {
            start = end = default;
            return false;
        }

        start = LocalToUtc(calendar.TimeZone, day, calendar.Opens);
        end = LocalToUtc(calendar.TimeZone, day, calendar.Closes);
        return end > start;
    }

    /// <summary>
    /// Converts a local wall-clock time to an instant. A time skipped by a spring-forward change moves to the
    /// first instant after the gap; a time repeated by an autumn change uses its first occurrence.
    /// (UK changes happen at 01:00–02:00 on a Sunday, so the seeded weekday hours never hit either case.)
    /// </summary>
    private static DateTimeOffset LocalToUtc(TimeZoneInfo zone, DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);

        if (zone.IsInvalidTime(local))
        {
            // Gaps start and end on whole minutes, so count up from the start of the minute: 01:15:30 in a
            // 01:00–02:00 gap becomes 02:00:00, not 02:00:30.
            local = local.AddTicks(-(local.Ticks % TimeSpan.TicksPerMinute));
            for (var guard = 0; zone.IsInvalidTime(local) && guard < 24 * 60; guard++)
            {
                local = local.AddMinutes(1);
            }
        }

        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);

        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
