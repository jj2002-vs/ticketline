using System.Globalization;
using Ticketline.Api.Sla;
using Ticketline.Api.Sla.Holidays;
using Xunit.Sdk;

namespace Ticketline.Api.Tests.Sla;

/// <summary>A working calendar with a readable name, for property tests that run across many calendars.</summary>
internal sealed class TestCalendar(string name, WorkingCalendar calendar)
{
    private readonly Lazy<TimeSpan> _longestTarget = new(() => LongestTargetFor(calendar));

    public string Name { get; } = name;

    public WorkingCalendar Calendar { get; } = calendar;

    public TimeZoneInfo Zone => Calendar.TimeZone;

    /// <summary>
    /// The longest business-hours target these hours can be given: 90 days, or less when the SLA settings would refuse
    /// that much on these hours (<see cref="BusinessTime.Capacity"/> from any start in the test range). Generated
    /// durations stay within it, as real targets do, so <see cref="BusinessTime.Add"/> never has to look further than
    /// its bounded window.
    /// </summary>
    public TimeSpan LongestTarget => _longestTarget.Value;

    /// <summary>An instant as UTC and as the calendar's local wall-clock time, for failure messages.</summary>
    public string Describe(DateTimeOffset instant) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{instant.UtcDateTime:yyyy-MM-dd HH:mm:ss.fffffff}Z ({TimeZoneInfo.ConvertTime(instant, Zone):ddd yyyy-MM-dd HH:mm:ss.fffffff zzz} local, given as {instant:zzz})");

    public override string ToString() => Name;

    private static TimeSpan LongestTargetFor(WorkingCalendar calendar)
    {
        var longest = Gen.MaxTarget;
        for (var start = Gen.RangeStart; start < Gen.RangeEnd; start = start.AddMonths(6))
        {
            var capacity = BusinessTime.Capacity(calendar, start);
            longest = capacity < longest ? capacity : longest;
        }
        return TimeSpan.FromMinutes(Math.Floor(longest.TotalMinutes));
    }
}

/// <summary>
/// The calendars the SLA maths is tested against: the seeded UK calendar with the real bank holidays, weekend desks,
/// round-the-clock and very short days, days that open or close inside the hour the clocks skip or repeat, and other
/// time zones. Holidays come from the bundled GOV.UK snapshot, which ends in 2029.
/// </summary>
internal static class TestCalendars
{
    public static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    public static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    public static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public static readonly TimeZoneInfo Utc = TimeZoneInfo.FindSystemTimeZoneById("UTC");

    private static readonly DayOfWeek[] Weekdays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    private static readonly DayOfWeek[] EveryDay = Enum.GetValues<DayOfWeek>();

    public static readonly IReadOnlySet<DateOnly> EnglandAndWales = Division(HolidayDivisions.EnglandAndWales);
    public static readonly IReadOnlySet<DateOnly> Scotland = Division(HolidayDivisions.Scotland);
    public static readonly IReadOnlySet<DateOnly> NorthernIreland = Division(HolidayDivisions.NorthernIreland);
    private static readonly IReadOnlySet<DateOnly> NoHolidays = new HashSet<DateOnly>();

    public static readonly IReadOnlyList<TestCalendar> All =
    [
        new("UK England and Wales, Mon-Fri 09:00-17:00", WorkingCalendar.UkEnglandAndWales(EnglandAndWales)),
        new("Scotland Saturday desk, Mon-Sat 08:00-18:00", Make(London, [.. Weekdays, DayOfWeek.Saturday], "08:00", "18:00", Scotland)),
        new("London every day 00:00-23:59", Make(London, EveryDay, "00:00", "23:59", NorthernIreland)),
        new("London weekends 01:30-17:00, opening in the hour the clocks change", Make(London, [DayOfWeek.Saturday, DayOfWeek.Sunday], "01:30", "17:00", NoHolidays)),
        new("London Sundays 00:30-01:30, closing in the hour the clocks change", Make(London, [DayOfWeek.Sunday], "00:30", "01:30", NoHolidays)),
        new("London Sundays 01:15:30-01:45:45, in the hour the clocks change, to the second", Make(London, [DayOfWeek.Sunday], "01:15:30", "01:45:45", NoHolidays)),
        new("London Mon-Fri 08:00-08:30", Make(London, Weekdays, "08:00", "08:30", EnglandAndWales)),
        new("London Saturdays 09:00-13:00", Make(London, [DayOfWeek.Saturday], "09:00", "13:00", EnglandAndWales)),
        new("Paris Mon-Fri 09:00-17:00", Make(Paris, Weekdays, "09:00", "17:00", EnglandAndWales)),
        new("Paris every day 02:15-03:45, across the hour the clocks change", Make(Paris, EveryDay, "02:15", "03:45", NoHolidays)),
        new("New York Mon-Fri 09:00-17:00", Make(NewYork, Weekdays, "09:00", "17:00", EnglandAndWales)),
        new("New York every day 01:00-03:00, across the hour the clocks change", Make(NewYork, EveryDay, "01:00", "03:00", NoHolidays)),
        new("UTC Mon-Fri 09:00-17:00", Make(Utc, Weekdays, "09:00", "17:00", EnglandAndWales)),
        new("UTC every day 00:00-23:59:59", Make(Utc, EveryDay, "00:00", "23:59:59", NoHolidays)),
    ];

    public static TheoryData<string> Names => new(All.Select(c => c.Name));

    public static TestCalendar Get(string name) => All.Single(c => c.Name == name);

    public static WorkingCalendar Make(
        TimeZoneInfo zone, IEnumerable<DayOfWeek> days, string opens, string closes, IReadOnlySet<DateOnly> holidays) =>
        new(zone, days.ToHashSet(), TimeOnly.Parse(opens, CultureInfo.InvariantCulture), TimeOnly.Parse(closes, CultureInfo.InvariantCulture), holidays);

    private static HashSet<DateOnly> Division(string division) =>
        BundledHolidays.Load().Where(h => h.Division == division).Select(h => h.Date).ToHashSet();
}

/// <summary>
/// Random instants and durations for the property tests, biased towards the places bugs hide: opening and closing
/// times, local midnight, the instants the clocks change, and durations of zero, a tick, five minutes and the longest
/// target the hours allow.
/// </summary>
internal static class Gen
{
    /// <summary>Instants are drawn from 2024 to 2031 inclusive.</summary>
    public static readonly DateTimeOffset RangeStart = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset RangeEnd = new(2032, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The longest SLA target an admin can set: 90 days of minutes.</summary>
    public static readonly TimeSpan MaxTarget = TimeSpan.FromMinutes(129_600);

    private static readonly Dictionary<string, IReadOnlyList<DateTimeOffset>> ClockChangeCache = [];

    public static DateTimeOffset Instant(Random rng, TestCalendar calendar)
    {
        var instant = rng.Next(10) switch
        {
            < 4 => Uniform(rng),
            < 7 => Jitter(rng, LocalOn(rng, calendar, rng.Next(2) == 0 ? calendar.Calendar.Opens : calendar.Calendar.Closes)),
            7 => Jitter(rng, LocalOn(rng, calendar, TimeOnly.MinValue)),
            _ => ClockChanges(calendar.Zone) is { Count: > 0 } changes
                ? Jitter(rng, changes[rng.Next(changes.Count)])
                : Uniform(rng),
        };

        // A quarter of instants arrive with an arbitrary offset; the maths must only care about the instant.
        return rng.Next(4) == 0 ? WithAnyOffset(rng, instant) : instant;
    }

    /// <summary>The same instant, written with a random offset between −14:00 and +14:00.</summary>
    public static DateTimeOffset WithAnyOffset(Random rng, DateTimeOffset instant) =>
        instant.ToOffset(TimeSpan.FromMinutes(rng.Next(-14 * 60, 14 * 60 + 1)));

    /// <summary>A working time to add: anything from zero to the calendar's <see cref="TestCalendar.LongestTarget"/>.</summary>
    public static TimeSpan Duration(Random rng, TestCalendar calendar)
    {
        var longest = calendar.LongestTarget;
        var duration = rng.Next(20) switch
        {
            < 2 => TimeSpan.Zero,
            < 4 => TimeSpan.FromTicks(rng.NextInt64(1, TimeSpan.TicksPerMinute + 1)),
            4 => TimeSpan.FromMinutes(5),
            5 => (calendar.Calendar.Closes - calendar.Calendar.Opens) * rng.Next(1, 4),
            6 => longest,
            < 13 => TimeSpan.FromTicks(rng.NextInt64(1, TimeSpan.TicksPerDay)),
            < 18 => TimeSpan.FromTicks(rng.NextInt64(1, 14 * TimeSpan.TicksPerDay)),
            _ => TimeSpan.FromTicks(rng.NextInt64(1, longest.Ticks + 1)),
        };
        return duration <= longest ? duration : TimeSpan.FromTicks(rng.NextInt64(longest.Ticks + 1));
    }

    /// <summary>
    /// An SLA target in whole minutes, as an admin could set it: 5 minutes, the longest the hours allow (90 days for a
    /// 24/7 clock), or anything between, spread evenly over the orders of magnitude so short and long targets both come up.
    /// </summary>
    public static int TargetMinutes(Random rng, TestCalendar calendar, bool usesBusinessHours)
    {
        var longest = usesBusinessHours ? (int)calendar.LongestTarget.TotalMinutes : (int)MaxTarget.TotalMinutes;
        return rng.Next(8) switch
        {
            0 => 5,
            1 => longest,
            _ => Math.Clamp((int)Math.Round(5 * Math.Exp(rng.NextDouble() * Math.Log(longest / 5.0))), 5, longest),
        };
    }

    /// <summary>A later instant, from the same one to four months on, often within the same second or minute.</summary>
    public static DateTimeOffset Later(Random rng, DateTimeOffset instant) => rng.Next(8) switch
    {
        0 => instant,
        1 => instant.AddTicks(rng.NextInt64(1, TimeSpan.TicksPerSecond)),
        2 => instant.AddTicks(rng.NextInt64(1, TimeSpan.TicksPerMinute)),
        3 => instant.AddTicks(rng.NextInt64(1, TimeSpan.TicksPerHour)),
        4 => instant.AddTicks(rng.NextInt64(1, TimeSpan.TicksPerDay)),
        5 => instant.AddTicks(rng.NextInt64(1, 14 * TimeSpan.TicksPerDay)),
        6 => instant.AddMinutes(rng.Next(1, 600)),
        _ => instant.AddTicks(rng.NextInt64(1, 120 * TimeSpan.TicksPerDay)),
    };

    public static DateTimeOffset Uniform(Random rng) =>
        RangeStart.AddTicks(rng.NextInt64((RangeEnd - RangeStart).Ticks));

    /// <summary>Every instant in the test range at which <paramref name="zone"/>'s UTC offset changes.</summary>
    public static IReadOnlyList<DateTimeOffset> ClockChanges(TimeZoneInfo zone)
    {
        lock (ClockChangeCache)
        {
            if (!ClockChangeCache.TryGetValue(zone.Id, out var changes))
            {
                changes = FindClockChanges(zone);
                ClockChangeCache[zone.Id] = changes;
            }
            return changes;
        }
    }

    private static List<DateTimeOffset> FindClockChanges(TimeZoneInfo zone)
    {
        var changes = new List<DateTimeOffset>();
        for (var hour = RangeStart; hour < RangeEnd; hour = hour.AddHours(1))
        {
            if (zone.GetUtcOffset(hour) == zone.GetUtcOffset(hour.AddHours(1)))
            {
                continue;
            }

            // The change is in (hour, hour + 1h]: narrow it down to the minute.
            var before = hour;
            var after = hour.AddHours(1);
            while (after - before > TimeSpan.FromMinutes(1))
            {
                var middle = before.AddTicks((after - before).Ticks / 2);
                if (zone.GetUtcOffset(middle) == zone.GetUtcOffset(before)) before = middle;
                else after = middle;
            }
            changes.Add(new DateTimeOffset(after.UtcDateTime.Ticks - (after.UtcDateTime.Ticks % TimeSpan.TicksPerMinute), TimeSpan.Zero));
        }
        return changes;
    }

    /// <summary>A local wall-clock time on a random day of the range, as an instant (a skipped time reads as standard time).</summary>
    private static DateTimeOffset LocalOn(Random rng, TestCalendar calendar, TimeOnly time)
    {
        var day = DateOnly.FromDateTime(RangeStart.UtcDateTime).AddDays(rng.Next((RangeEnd - RangeStart).Days));
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, calendar.Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static DateTimeOffset Jitter(Random rng, DateTimeOffset instant) => rng.Next(9) switch
    {
        0 => instant,
        1 => instant.AddTicks(1),
        2 => instant.AddTicks(-1),
        3 => instant.AddSeconds(rng.Next(2) == 0 ? 1 : -1),
        4 => instant.AddMinutes(rng.Next(2) == 0 ? 1 : -1),
        5 => instant.AddSeconds(rng.Next(-120, 121)),
        6 => instant.AddMinutes(rng.Next(-90, 91)),
        _ => instant.AddTicks(rng.NextInt64(-TimeSpan.TicksPerHour, TimeSpan.TicksPerHour)),
    };

    /// <summary>Two durations whose sum is still a possible target on the calendar.</summary>
    public static (TimeSpan First, TimeSpan Second) TwoDurations(Random rng, TestCalendar calendar)
    {
        var first = Duration(rng, calendar);
        var second = Duration(rng, calendar);
        var room = calendar.LongestTarget - first;
        return (first, second <= room ? second : TimeSpan.FromTicks(rng.NextInt64(room.Ticks + 1)));
    }
}

/// <summary>Assertions for property tests that say which generated case broke, not just which values differed.</summary>
internal static class Expect
{
    public static void That(bool condition, Func<string> describe)
    {
        if (!condition)
        {
            throw new XunitException(describe());
        }
    }

    public static void Equal<T>(T expected, T actual, Func<string> describe)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new XunitException($"{describe()}{Environment.NewLine}Expected: {Format(expected)}{Environment.NewLine}Actual:   {Format(actual)}");
        }
    }

    /// <summary>Instants to the tick, in UTC, so a one-tick difference shows.</summary>
    private static string Format(object? value) => value switch
    {
        null => "(null)",
        DateTimeOffset instant => instant.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };
}
