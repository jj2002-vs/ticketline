using Ticketline.Api.Sla;
using static Ticketline.Api.Tests.Sla.Rules.RulesTestTime;

namespace Ticketline.Api.Tests.Sla;

/// <summary>
/// Working-time arithmetic for SLA clocks: Mon–Fri 09:00–17:00 UK time, with bank holidays (the calendar and the
/// <c>Uk</c> and <c>Utc</c> helpers are shared with the rules tests, from <c>RulesTestTime</c>).
/// All dates are in 2027. Times are written as UK wall-clock time unless a test says UTC.
/// </summary>
public sealed class BusinessTimeTests
{
    private static readonly TimeZoneInfo London = Calendar.TimeZone;

    private static TimeSpan Hours(double hours) => TimeSpan.FromHours(hours);

    // ---- Where the clock starts ----

    [Fact]
    public void Ticket_created_Friday_evening_starts_Monday_0900()
    {
        Assert.Equal(Uk(6, 21, 9), BusinessTime.Add(Calendar, Uk(6, 18, 18, 30), TimeSpan.Zero));
        Assert.Equal(Uk(6, 21, 10), BusinessTime.Add(Calendar, Uk(6, 18, 18, 30), Hours(1)));
    }

    [Fact]
    public void Ticket_created_on_Saturday_starts_Monday_0900() =>
        Assert.Equal(Uk(6, 21, 11), BusinessTime.Add(Calendar, Uk(6, 19, 14), Hours(2)));

    [Fact]
    public void Ticket_created_on_bank_holiday_starts_next_working_day() =>
        // Mon 3 May is the early May bank holiday.
        Assert.Equal(Uk(5, 4, 10), BusinessTime.Add(Calendar, Uk(5, 3, 10), Hours(1)));

    [Fact]
    public void Ticket_created_at_exactly_1700_starts_next_morning() =>
        Assert.Equal(Uk(6, 16, 10), BusinessTime.Add(Calendar, Uk(6, 15, 17), Hours(1)));

    [Fact]
    public void Ticket_created_at_exactly_0900_counts_from_0900() =>
        Assert.Equal(Uk(6, 15, 10), BusinessTime.Add(Calendar, Uk(6, 15, 9), Hours(1)));

    [Fact]
    public void Zero_duration_returns_the_start_inside_working_hours_and_the_next_opening_outside()
    {
        Assert.Equal(Uk(6, 15, 11, 30), BusinessTime.Add(Calendar, Uk(6, 15, 11, 30), TimeSpan.Zero));
        Assert.Equal(Uk(6, 16, 9), BusinessTime.Add(Calendar, Uk(6, 15, 20), TimeSpan.Zero));
        Assert.Equal(Uk(6, 15, 9), BusinessTime.Add(Calendar, Uk(6, 15, 7, 45), TimeSpan.Zero));
    }

    // ---- Where the clock ends ----

    [Fact]
    public void Due_exactly_at_window_end_is_1700_not_next_day() =>
        Assert.Equal(Uk(6, 15, 17), BusinessTime.Add(Calendar, Uk(6, 15, 16), Hours(1)));

    [Fact]
    public void Due_time_skips_weekend_and_bank_holidays() =>
        // Fri 24 Dec 16:00 + 2h: 1h on Friday, then Sat, Sun, and the bank holidays Mon 27 and Tue 28 are skipped.
        Assert.Equal(Uk(12, 29, 10), BusinessTime.Add(Calendar, Uk(12, 24, 16), Hours(2)));

    [Theory]
    [InlineData(14, 9, 40, 18, 17)] // Mon 14 Jun 09:00 + 40h = Fri 18 Jun 17:00, the same week
    [InlineData(16, 13, 40, 23, 13)] // Wed 16 Jun 13:00 + 40h = Wed 23 Jun 13:00 (a working week later)
    [InlineData(14, 9, 8, 14, 17)] // Mon 14 Jun 09:00 + one working day = Mon 17:00
    [InlineData(14, 9, 9, 15, 10)] // Mon 14 Jun 09:00 + 9h = Tue 15 Jun 10:00
    public void Long_targets_land_on_the_right_day(int startDay, int startHour, double hours, int dueDay, int dueHour) =>
        Assert.Equal(Uk(6, dueDay, dueHour), BusinessTime.Add(Calendar, Uk(6, startDay, startHour), Hours(hours)));

    // ---- Clock changes ----

    [Fact]
    public void Two_hour_target_across_spring_clock_change_is_due_Monday_1000_BST()
    {
        // Fri 26 Mar 16:00 is GMT (16:00 UTC). Clocks go forward on Sun 28 Mar. Mon 29 Mar 10:00 BST is 09:00 UTC.
        var due = BusinessTime.Add(Calendar, Utc(3, 26, 16), Hours(2));

        Assert.Equal(Utc(3, 29, 9), due);
        Assert.Equal(Uk(3, 29, 10), due);
    }

    [Fact]
    public void Autumn_clock_change_keeps_working_window_at_local_0900()
    {
        // Fri 29 Oct 16:00 BST is 15:00 UTC. Clocks go back on Sun 31 Oct. Mon 1 Nov 10:00 GMT is 10:00 UTC.
        var due = BusinessTime.Add(Calendar, Utc(10, 29, 15), Hours(2));

        Assert.Equal(Utc(11, 1, 10), due);
        Assert.Equal(Uk(11, 1, 10), due);
    }

    [Fact]
    public void Window_is_built_in_local_time_not_utc()
    {
        // Summer (BST, UTC+1): 08:30 UTC is 09:30 local, inside hours; 16:30 UTC is 17:30 local, outside.
        Assert.True(BusinessTime.IsWorking(Calendar, Utc(6, 15, 8, 30)));
        Assert.False(BusinessTime.IsWorking(Calendar, Utc(6, 15, 16, 30)));

        // Winter (GMT): 08:30 UTC is 08:30 local, before opening.
        Assert.False(BusinessTime.IsWorking(Calendar, Utc(1, 11, 8, 30)));
    }

    [Fact]
    public void An_opening_time_the_clocks_skip_moves_to_the_end_of_the_gap_not_a_few_seconds_after()
    {
        // A Sunday desk open 01:30:30–03:00. On 28 March the clocks jump from 01:00 GMT to 02:00 BST, so 01:30:30 never
        // happens and the desk opens when the gap ends, at 02:00:00 BST (01:00 UTC), for a full hour. Stepping the
        // skipped time on a minute at a time used to open it at 02:00:30.
        var sundays = new WorkingCalendar(
            London, new HashSet<DayOfWeek> { DayOfWeek.Sunday }, new TimeOnly(1, 30, 30), new TimeOnly(3, 0), new HashSet<DateOnly>());

        Assert.Equal(Utc(3, 28, 1), BusinessTime.Add(sundays, Utc(3, 27, 12), TimeSpan.Zero));
        Assert.True(BusinessTime.IsWorking(sundays, Utc(3, 28, 1)));
        Assert.Equal(Hours(1), BusinessTime.Between(sundays, Utc(3, 27, 12), Utc(3, 29, 0)));
    }

    [Fact]
    public void Working_time_across_spring_clock_change_counts_local_hours() =>
        Assert.Equal(Hours(2), BusinessTime.Between(Calendar, Utc(3, 26, 16), Utc(3, 29, 9)));

    // ---- Measuring working time ----

    [Fact]
    public void Between_across_nights_and_a_weekend_sums_the_working_windows() =>
        // Fri 15:00 → Tue 11:00: 2h Friday + 8h Monday + 2h Tuesday.
        Assert.Equal(Hours(12), BusinessTime.Between(Calendar, Uk(6, 18, 15), Uk(6, 22, 11)));

    [Fact]
    public void Pause_overnight_consumes_no_business_time() =>
        Assert.Equal(TimeSpan.Zero, BusinessTime.Between(Calendar, Uk(6, 15, 17, 30), Uk(6, 16, 8, 30)));

    [Fact]
    public void Pause_over_a_weekend_consumes_only_the_working_time_inside_it() =>
        // Paused Fri 16:00, resumed Mon 10:00: 1h Friday + 1h Monday.
        Assert.Equal(Hours(2), BusinessTime.Between(Calendar, Uk(6, 18, 16), Uk(6, 21, 10)));

    [Fact]
    public void Between_returns_zero_when_to_is_not_after_from()
    {
        Assert.Equal(TimeSpan.Zero, BusinessTime.Between(Calendar, Uk(6, 15, 12), Uk(6, 15, 12)));
        Assert.Equal(TimeSpan.Zero, BusinessTime.Between(Calendar, Uk(6, 15, 12), Uk(6, 15, 11)));
    }

    [Fact]
    public void Between_skips_bank_holidays() =>
        // Fri 24 Dec 16:00 → Wed 29 Dec 10:00: 1h Friday + 1h Wednesday.
        Assert.Equal(Hours(2), BusinessTime.Between(Calendar, Uk(12, 24, 16), Uk(12, 29, 10)));

    [Theory]
    [InlineData(6, 18, 18, 30, 0.25)] // Friday evening, 15 minutes
    [InlineData(6, 15, 9, 0, 8)] // Tuesday opening, one working day
    [InlineData(6, 16, 13, 17, 41.5)] // midweek, odd minutes, over a weekend
    [InlineData(3, 26, 16, 0, 2)] // across the spring clock change
    [InlineData(10, 29, 16, 0, 3)] // across the autumn clock change
    [InlineData(12, 23, 14, 0, 12)] // across the Christmas weekend and bank holidays
    public void Add_then_Between_round_trips(int month, int day, int hour, int minute, double hours)
    {
        var start = Uk(month, day, hour, minute);
        var due = BusinessTime.Add(Calendar, start, Hours(hours));

        Assert.Equal(Hours(hours), BusinessTime.Between(Calendar, start, due));
    }

    // ---- Is it working time? ----

    [Theory]
    [InlineData(15, 9, 0, 0, true)] // Tuesday 09:00:00, opening
    [InlineData(15, 16, 59, 59, true)] // Tuesday 16:59:59
    [InlineData(15, 17, 0, 0, false)] // Tuesday 17:00:00, closing
    [InlineData(15, 8, 59, 59, false)] // Tuesday 08:59:59
    [InlineData(19, 12, 0, 0, false)] // Saturday midday
    public void IsWorking_respects_the_window_boundaries(int day, int hour, int minute, int second, bool expected) =>
        Assert.Equal(expected, BusinessTime.IsWorking(Calendar, Uk(6, day, hour, minute, second)));

    [Fact]
    public void IsWorking_is_false_on_a_bank_holiday() =>
        Assert.False(BusinessTime.IsWorking(Calendar, Uk(5, 3, 12)));

    // ---- Inputs ----

    [Fact]
    public void Non_utc_input_offsets_are_normalised_and_results_are_utc()
    {
        var startUtc = Utc(6, 15, 10);
        var sameInstantInTokyo = startUtc.ToOffset(TimeSpan.FromHours(9));

        var due = BusinessTime.Add(Calendar, sameInstantInTokyo, Hours(1));

        Assert.Equal(BusinessTime.Add(Calendar, startUtc, Hours(1)), due);
        Assert.Equal(TimeSpan.Zero, due.Offset);
    }

    [Fact]
    public void A_negative_duration_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BusinessTime.Add(Calendar, Uk(6, 15, 10), Hours(-1)));

    [Theory]
    [InlineData(17, 0, 9, 0)]
    [InlineData(9, 0, 9, 0)]
    public void Opening_at_or_after_closing_is_rejected(int opensHour, int opensMinute, int closesHour, int closesMinute) =>
        Assert.Throws<ArgumentException>(() => new WorkingCalendar(
            London,
            new HashSet<DayOfWeek> { DayOfWeek.Monday },
            new TimeOnly(opensHour, opensMinute),
            new TimeOnly(closesHour, closesMinute),
            new HashSet<DateOnly>()));

    [Fact]
    public void A_calendar_without_working_days_can_never_fit_a_target()
    {
        var neverOpen = new WorkingCalendar(London, new HashSet<DayOfWeek>(), new TimeOnly(9, 0), new TimeOnly(17, 0), new HashSet<DateOnly>());

        Assert.Throws<InvalidOperationException>(() => BusinessTime.Add(neverOpen, Uk(6, 15, 10), Hours(1)));
        Assert.Equal(TimeSpan.Zero, BusinessTime.Between(neverOpen, Uk(6, 14, 9), Uk(6, 21, 9)));
    }

    [Fact]
    public void An_absurdly_long_target_fails_clearly_instead_of_looping() =>
        // About two years of 8-hour days is roughly 4,200 working hours.
        Assert.Throws<InvalidOperationException>(() => BusinessTime.Add(Calendar, Uk(6, 15, 10), Hours(10_000)));

    [Fact]
    public void Whatever_Capacity_allows_fits_from_then_on()
    {
        // The SLA settings refuse targets longer than Capacity, so Add has to find a due time for any target up to it.
        var halfHour = new WorkingCalendar(
            London, new HashSet<DayOfWeek> { DayOfWeek.Monday }, new TimeOnly(9, 0), new TimeOnly(9, 30), new HashSet<DateOnly>());
        var start = Uk(6, 15, 10);
        var capacity = BusinessTime.Capacity(halfHour, start);

        Assert.InRange(capacity, Hours(45), Hours(52)); // about 100 Mondays in two years, less a month
        var due = BusinessTime.Add(halfHour, start, capacity);
        Assert.Equal(capacity, BusinessTime.Between(halfHour, start, due));
        Assert.Throws<InvalidOperationException>(() => BusinessTime.Add(halfHour, start, capacity * 2));
    }
}
