using Ticketline.Api.Sla;

namespace Ticketline.Api.Tests.Sla;

/// <summary>
/// Laws that working-time arithmetic must obey for any calendar, start and duration. Each property runs
/// <see cref="PropertyCheck.DefaultCases"/> generated cases per calendar, starting from 2024 to 2031 and biased towards
/// opening and closing times, local midnight and clock changes (see <see cref="Gen"/>). Durations stay within what the
/// SLA settings allow on each calendar. Comparisons are exact, to the tick.
/// </summary>
public sealed class BusinessTimePropertyTests
{
    public static TheoryData<string> Calendars => TestCalendars.Names;

    [Theory]
    [MemberData(nameof(Calendars))]
    public void Between_measures_exactly_the_working_time_Add_added(string name)
    {
        var calendar = TestCalendars.Get(name);
        PropertyCheck.ForAll($"Between(s, Add(s, d)) == d on {name}", rng =>
        {
            var start = Gen.Instant(rng, calendar);
            var duration = Gen.Duration(rng, calendar);

            var due = BusinessTime.Add(calendar.Calendar, start, duration);

            Expect.Equal(duration, BusinessTime.Between(calendar.Calendar, start, due),
                () => $"start {calendar.Describe(start)} + {duration} = {calendar.Describe(due)}");
            Expect.That(due - start >= duration, () => $"working time can't pass faster than real time: {calendar.Describe(start)} + {duration}");
        });
    }

    [Theory]
    [MemberData(nameof(Calendars))]
    public void Add_is_strictly_increasing_in_the_duration(string name)
    {
        var calendar = TestCalendars.Get(name);
        PropertyCheck.ForAll($"Add is monotonic on {name}", rng =>
        {
            var start = Gen.Instant(rng, calendar);
            var (shorter, extra) = Gen.TwoDurations(rng, calendar);
            var longer = rng.Next(3) == 0 ? shorter + TimeSpan.FromTicks(1) : shorter + extra;

            var early = BusinessTime.Add(calendar.Calendar, start, shorter);
            var late = BusinessTime.Add(calendar.Calendar, start, longer);

            if (longer > shorter)
            {
                Expect.That(early < late, () => $"{calendar.Describe(start)}: +{shorter} = {calendar.Describe(early)}, +{longer} = {calendar.Describe(late)}");
            }
            else
            {
                Expect.Equal(early, late, () => $"{calendar.Describe(start)} + {shorter}");
            }
        });
    }

    [Theory]
    [MemberData(nameof(Calendars))]
    public void Adding_in_two_steps_lands_where_adding_the_sum_does(string name)
    {
        var calendar = TestCalendars.Get(name);
        PropertyCheck.ForAll($"Add(Add(s, a), b) == Add(s, a + b) on {name}", rng =>
        {
            var start = Gen.Instant(rng, calendar);
            var (first, second) = Gen.TwoDurations(rng, calendar);
            // A zero second step is the one exception (Add(17:00, 0) is the next opening), covered by an example test.
            second += TimeSpan.FromTicks(1);

            var stepped = BusinessTime.Add(calendar.Calendar, BusinessTime.Add(calendar.Calendar, start, first), second);

            Expect.Equal(BusinessTime.Add(calendar.Calendar, start, first + second), stepped,
                () => $"{calendar.Describe(start)} + {first} + {second}");
        });
    }

    [Theory]
    [MemberData(nameof(Calendars))]
    public void Between_adds_up_over_any_split_point(string name)
    {
        var calendar = TestCalendars.Get(name);
        PropertyCheck.ForAll($"Between is additive on {name}", rng =>
        {
            // Points weeks or months apart at most, like the pauses and resumes of a real clock.
            var from = Gen.Instant(rng, calendar);
            var split = Gen.Later(rng, from);
            var to = Gen.Later(rng, split);

            var whole = BusinessTime.Between(calendar.Calendar, from, to);
            var parts = BusinessTime.Between(calendar.Calendar, from, split) + BusinessTime.Between(calendar.Calendar, split, to);

            Expect.Equal(whole, parts, () => $"{calendar.Describe(from)} | {calendar.Describe(split)} | {calendar.Describe(to)}");
            Expect.That(whole <= to - from, () => $"more working time than real time between {calendar.Describe(from)} and {calendar.Describe(to)}");
            Expect.Equal(TimeSpan.Zero, BusinessTime.Between(calendar.Calendar, to, from), () => $"backwards from {calendar.Describe(to)}");
        });
    }

    [Theory]
    [MemberData(nameof(Calendars))]
    public void IsWorking_agrees_with_where_Add_starts_and_stops_counting(string name)
    {
        var calendar = TestCalendars.Get(name);
        var tick = TimeSpan.FromTicks(1);
        PropertyCheck.ForAll($"IsWorking agrees with Add on {name}", rng =>
        {
            var start = Gen.Instant(rng, calendar);
            var working = BusinessTime.IsWorking(calendar.Calendar, start);

            // Adding nothing stays put during working hours and moves to the next opening otherwise...
            var counting = BusinessTime.Add(calendar.Calendar, start, TimeSpan.Zero);
            Expect.Equal(working, counting == start, () => $"IsWorking({calendar.Describe(start)}) = {working}, but Add(s, 0) = {calendar.Describe(counting)}");
            Expect.That(BusinessTime.IsWorking(calendar.Calendar, counting), () => $"counting starts at {calendar.Describe(counting)}, which isn't working time");
            Expect.Equal(TimeSpan.Zero, BusinessTime.Between(calendar.Calendar, start, counting), () => $"working time skipped before {calendar.Describe(counting)}");

            // ...a one-tick step counts exactly when the instant is working...
            Expect.Equal(working ? tick : TimeSpan.Zero, BusinessTime.Between(calendar.Calendar, start, start + tick),
                () => $"one tick from {calendar.Describe(start)}");

            // ...and the last tick Add counts is a working one.
            var duration = Gen.Duration(rng, calendar) + tick;
            var due = BusinessTime.Add(calendar.Calendar, start, duration);
            Expect.That(BusinessTime.IsWorking(calendar.Calendar, due - tick), () => $"{calendar.Describe(start)} + {duration} = {calendar.Describe(due)}, but the tick before isn't working");
        });
    }

    [Theory]
    [MemberData(nameof(Calendars))]
    public void IsWorking_follows_the_local_wall_clock_outside_a_repeated_hour(string name)
    {
        var calendar = TestCalendars.Get(name);
        var c = calendar.Calendar;
        PropertyCheck.ForAll($"IsWorking matches the wall clock on {name}", rng =>
        {
            var instant = Gen.Instant(rng, calendar);
            var local = TimeZoneInfo.ConvertTime(instant, calendar.Zone).DateTime;
            if (calendar.Zone.IsAmbiguousTime(local))
            {
                return; // the wall clock reads the same twice; the window uses the first occurrence (example tests cover it)
            }

            var day = DateOnly.FromDateTime(local);
            var time = TimeOnly.FromDateTime(local);
            var expected = c.WorkDays.Contains(day.DayOfWeek) && !c.Holidays.Contains(day) && time >= c.Opens && time < c.Closes;

            Expect.Equal(expected, BusinessTime.IsWorking(c, instant), () => calendar.Describe(instant));
        });
    }

    /// <summary>
    /// Not random: every 15 seconds for two hours either side of every clock change from 2024 to 2031, where a
    /// window opening or closing inside the skipped or repeated hour could land a few seconds out. (Every opening and
    /// closing time in <see cref="TestCalendars"/> is a multiple of 15 seconds.)
    /// </summary>
    [Theory]
    [MemberData(nameof(Calendars))]
    public void IsWorking_follows_the_local_wall_clock_all_around_every_clock_change(string name)
    {
        var calendar = TestCalendars.Get(name);
        var c = calendar.Calendar;
        foreach (var change in Gen.ClockChanges(calendar.Zone))
        {
            for (var instant = change.AddHours(-2); instant <= change.AddHours(2); instant = instant.AddSeconds(15))
            {
                var local = TimeZoneInfo.ConvertTime(instant, calendar.Zone).DateTime;
                if (calendar.Zone.IsAmbiguousTime(local))
                {
                    continue;
                }

                var day = DateOnly.FromDateTime(local);
                var time = TimeOnly.FromDateTime(local);
                var expected = c.WorkDays.Contains(day.DayOfWeek) && !c.Holidays.Contains(day) && time >= c.Opens && time < c.Closes;
                var at = instant;
                Expect.Equal(expected, BusinessTime.IsWorking(c, instant), () => calendar.Describe(at));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Calendars))]
    public void Results_depend_only_on_the_instant_not_the_offset_it_was_written_with(string name)
    {
        var calendar = TestCalendars.Get(name);
        PropertyCheck.ForAll($"offset independence on {name}", rng =>
        {
            var start = Gen.Instant(rng, calendar);
            var end = Gen.Later(rng, start);
            var duration = Gen.Duration(rng, calendar);
            var startElsewhere = Gen.WithAnyOffset(rng, start);
            var endElsewhere = Gen.WithAnyOffset(rng, end);

            var due = BusinessTime.Add(calendar.Calendar, start, duration);
            var dueElsewhere = BusinessTime.Add(calendar.Calendar, startElsewhere, duration);

            Expect.Equal(due.UtcTicks, dueElsewhere.UtcTicks, () => $"{calendar.Describe(start)} written as {startElsewhere:o}");
            Expect.Equal(TimeSpan.Zero, dueElsewhere.Offset, () => "Add returns UTC");
            Expect.Equal(
                BusinessTime.Between(calendar.Calendar, start, end),
                BusinessTime.Between(calendar.Calendar, startElsewhere, endElsewhere),
                () => $"{calendar.Describe(start)} to {calendar.Describe(end)}");
            Expect.Equal(
                BusinessTime.IsWorking(calendar.Calendar, start),
                BusinessTime.IsWorking(calendar.Calendar, startElsewhere),
                () => calendar.Describe(startElsewhere));
        });
    }
}
