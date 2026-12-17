using Ticketline.Api.Sla;
using Ticketline.Api.Sla.Rules;

namespace Ticketline.Api.Tests.Sla;

/// <summary>
/// SLA timers on real calendars: the bundled GOV.UK bank holidays, clock changes in London, Paris and New York, weekend
/// desks, round-the-clock and very short days, and dates after the bundled holidays end. Expected times are worked
/// out by hand (or by counting working days) rather than with the code under test.
/// </summary>
public sealed class SlaCalendarEdgeCaseTests
{
    private static readonly TimeZoneInfo London = TestCalendars.London;
    private static readonly HashSet<DateOnly> NoHolidays = [];
    private static readonly DayOfWeek[] Weekdays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    /// <summary>The seeded calendar with the bundled England and Wales bank holidays.</summary>
    private static readonly WorkingCalendar Seeded = WorkingCalendar.UkEnglandAndWales(TestCalendars.EnglandAndWales);

    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute = 0, int second = 0) =>
        new(year, month, day, hour, minute, second, TimeSpan.Zero);

    /// <summary>A wall-clock time in <paramref name="zone"/> (never one the clocks skip or repeat).</summary>
    private static DateTimeOffset Local(TimeZoneInfo zone, int year, int month, int day, int hour, int minute = 0)
    {
        var local = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        Assert.False(zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local));
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static DateTimeOffset Uk(int year, int month, int day, int hour, int minute = 0) => Local(London, year, month, day, hour, minute);

    private static ClockSnapshot Start(int targetMinutes, bool businessHours, DateTimeOffset at, WorkingCalendar calendar, int atRisk = 75) =>
        SlaClockRules.Start(targetMinutes, businessHours, atRisk, at, calendar);

    // ---------- The worked examples in docs/sla.md ----------

    [Fact]
    public void Docs_example_a_P3_ticket_raised_on_Friday_afternoon()
    {
        var raised = Uk(2027, 1, 15, 16, 30);

        var firstResponse = Start(240, true, raised, Seeded);
        Assert.Equal(Uk(2027, 1, 18, 12, 30), firstResponse.DueAt);
        Assert.Equal(Uk(2027, 1, 18, 11, 30), firstResponse.AtRiskAt);

        var resolution = Start(1440, true, raised, Seeded);
        Assert.Equal(Uk(2027, 1, 20, 16, 30), resolution.DueAt);
        Assert.Equal(Uk(2027, 1, 20, 10, 30), resolution.AtRiskAt);
    }

    [Fact]
    public void Docs_example_b_a_P2_ticket_over_Christmas_skips_the_bank_holidays_and_the_Boxing_Day_substitute()
    {
        var raised = Uk(2026, 12, 24, 15);

        Assert.Equal(Uk(2026, 12, 24, 16), Start(60, true, raised, Seeded).DueAt);
        Assert.Equal(Uk(2026, 12, 29, 15), Start(480, true, raised, Seeded).DueAt);
    }

    [Fact]
    public void Docs_example_c_a_P4_ticket_that_waits_for_the_requester()
    {
        var firstResponse = Start(480, true, Uk(2027, 1, 11, 10), Seeded);
        var resolution = Start(2400, true, Uk(2027, 1, 11, 10), Seeded);
        Assert.Equal(Uk(2027, 1, 18, 10), resolution.DueAt);

        var replied = SlaClockRules.Meet(firstResponse, Uk(2027, 1, 11, 11), Seeded);
        Assert.Null(replied.BreachedAt);

        var pending = SlaClockRules.Pause(resolution, Uk(2027, 1, 12, 12), Seeded);
        Assert.Equal(600, pending.AccumulatedMinutes);

        var resumed = SlaClockRules.Resume(pending, Uk(2027, 1, 14, 14), Seeded);
        Assert.Equal(Uk(2027, 1, 20, 12), resumed.DueAt);
        Assert.Equal(TimeSpan.FromHours(18), BusinessTime.Between(Seeded, Uk(2027, 1, 12, 12), Uk(2027, 1, 14, 14)));
    }

    [Fact]
    public void Docs_example_d_a_24_7_timer_across_the_spring_clock_change()
    {
        var clock = Start(240, false, Utc(2027, 3, 28, 0, 30), Seeded);

        Assert.Equal(Utc(2027, 3, 28, 4, 30), clock.DueAt);
        Assert.Equal(new DateTime(2027, 3, 28, 5, 30, 0), TimeZoneInfo.ConvertTime(clock.DueAt!.Value, London).DateTime);
    }

    // ---------- UK clock changes ----------

    [Fact]
    public void A_24_7_timer_across_the_autumn_clock_change_counts_the_25_hour_day_as_real_time()
    {
        // Saturday 30 October 2027 12:00 BST is 11:00 UTC. 24 real hours later the clocks have gone back, so the wall
        // clock reads 11:00 GMT on Sunday.
        var clock = Start(1440, false, Uk(2027, 10, 30, 12), Seeded);

        Assert.Equal(Utc(2027, 10, 31, 11), clock.DueAt);
        Assert.Equal(Utc(2027, 10, 31, 5), clock.AtRiskAt);
    }

    [Fact]
    public void A_weekend_desk_opening_in_the_hour_the_clocks_change()
    {
        // Open 01:30–17:00 at weekends. On 28 March 2027 01:30 never happens, so the desk opens when the clocks reach
        // 02:00 BST: 15 hours. On 31 October 2027 01:30 happens twice and the desk opens at the first: 16 hours 30.
        var weekends = TestCalendars.Make(London, [DayOfWeek.Saturday, DayOfWeek.Sunday], "01:30", "17:00", NoHolidays);

        Assert.Equal(TimeSpan.FromHours(15), BusinessTime.Between(weekends, Utc(2027, 3, 27, 20), Utc(2027, 3, 29, 0)));
        Assert.Equal(Utc(2027, 3, 28, 1), BusinessTime.Add(weekends, Utc(2027, 3, 27, 20), TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromHours(16.5), BusinessTime.Between(weekends, Utc(2027, 10, 30, 20), Utc(2027, 11, 1, 0)));
        Assert.Equal(Utc(2027, 10, 31, 0, 30), BusinessTime.Add(weekends, Utc(2027, 10, 30, 20), TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromHours(15.5), BusinessTime.Between(weekends, Utc(2027, 11, 6, 20), Utc(2027, 11, 8, 0)));
    }

    [Fact]
    public void A_desk_open_00_00_to_23_59_every_day_works_23_and_25_hour_days_in_real_time()
    {
        var everyDay = TestCalendars.Make(London, Enum.GetValues<DayOfWeek>(), "00:00", "23:59", NoHolidays);

        // Sunday 28 March 2027: local midnight is 00:00 UTC, and 23:59 BST is 22:59 UTC.
        Assert.Equal(new TimeSpan(22, 59, 0), BusinessTime.Between(everyDay, Utc(2027, 3, 28, 0), Utc(2027, 3, 28, 23)));
        // Sunday 31 October 2027: local midnight is 23:00 UTC on Saturday, and 23:59 GMT is 23:59 UTC.
        Assert.Equal(new TimeSpan(24, 59, 0), BusinessTime.Between(everyDay, Utc(2027, 10, 30, 23), Utc(2027, 11, 1, 0)));
    }

    // ---------- Weekend holidays and substitute days ----------

    [Fact]
    public void Christmas_on_a_weekend_moves_the_bank_holidays_to_the_Monday_and_Tuesday()
    {
        // 25 and 26 December 2027 are a Saturday and Sunday; GOV.UK lists Monday 27 and Tuesday 28 instead.
        Assert.Equal(Uk(2027, 12, 29, 10), BusinessTime.Add(Seeded, Uk(2027, 12, 24, 16), TimeSpan.FromHours(2)));
        Assert.Equal(TimeSpan.FromHours(2), BusinessTime.Between(Seeded, Uk(2027, 12, 24, 16), Uk(2027, 12, 29, 10)));
    }

    [Fact]
    public void A_Scottish_holiday_on_a_Sunday_takes_the_Monday_off_a_Saturday_desk()
    {
        // St Andrew's Day 2025 is Sunday 30 November, so Scotland's bank holiday is Monday 1 December.
        var saturdayDesk = TestCalendars.Make(London, [.. Weekdays, DayOfWeek.Saturday], "08:00", "18:00", TestCalendars.Scotland);

        Assert.Equal(Uk(2025, 12, 2, 9), BusinessTime.Add(saturdayDesk, Uk(2025, 11, 29, 17), TimeSpan.FromHours(2)));
    }

    [Fact]
    public void A_Saturday_desk_works_on_a_weekend_Christmas_and_New_Year_because_only_the_substitute_days_are_bank_holidays()
    {
        // GOV.UK lists the substitute weekdays (27 and 28 December 2027; 3 and 4 January 2028 in Scotland), not the
        // Saturdays themselves, so a desk that works Saturdays is open on Christmas Day and New Year's Day.
        var saturdayDesk = TestCalendars.Make(London, [.. Weekdays, DayOfWeek.Saturday], "08:00", "18:00", TestCalendars.Scotland);

        Assert.True(BusinessTime.IsWorking(saturdayDesk, Uk(2027, 12, 25, 10)));
        Assert.False(BusinessTime.IsWorking(saturdayDesk, Uk(2027, 12, 27, 10)));
        Assert.Equal(Uk(2028, 1, 1, 9), BusinessTime.Add(saturdayDesk, Uk(2027, 12, 31, 17), TimeSpan.FromHours(2)));
        Assert.Equal(Uk(2028, 1, 5, 9), BusinessTime.Add(saturdayDesk, Uk(2028, 1, 1, 17), TimeSpan.FromHours(2)));
    }

    // ---------- Weekend desks, 00:00–23:59 and very short days ----------

    [Fact]
    public void A_Saturday_desk_carries_Friday_evening_work_into_Saturday_morning()
    {
        var saturdayDesk = TestCalendars.Make(London, [.. Weekdays, DayOfWeek.Saturday], "08:00", "18:00", TestCalendars.Scotland);

        Assert.Equal(Uk(2027, 6, 12, 9), BusinessTime.Add(saturdayDesk, Uk(2027, 6, 11, 17), TimeSpan.FromHours(2)));
        Assert.Equal(Uk(2027, 6, 14, 9), BusinessTime.Add(saturdayDesk, Uk(2027, 6, 12, 17), TimeSpan.FromHours(2)));
    }

    [Fact]
    public void A_desk_open_00_00_to_23_59_loses_only_the_last_minute_of_each_day()
    {
        var everyDay = TestCalendars.Make(London, Enum.GetValues<DayOfWeek>(), "00:00", "23:59", NoHolidays);

        Assert.True(BusinessTime.IsWorking(everyDay, Uk(2027, 6, 14, 0)));
        Assert.True(BusinessTime.IsWorking(everyDay, Uk(2027, 6, 14, 23, 59).AddTicks(-1)));
        Assert.False(BusinessTime.IsWorking(everyDay, Uk(2027, 6, 14, 23, 59)));
        // A day's 1,439 minutes, then one more just after midnight.
        Assert.Equal(Uk(2027, 6, 15, 0, 1), BusinessTime.Add(everyDay, Uk(2027, 6, 14, 0), TimeSpan.FromHours(24)));
        // A 5-minute target raised at 23:57: 2 minutes before 23:59, 3 after midnight.
        Assert.Equal(Uk(2027, 6, 15, 0, 3), Start(5, true, Uk(2027, 6, 14, 23, 57), everyDay).DueAt);
    }

    [Fact]
    public void A_half_hour_desk_spreads_a_target_over_days_and_ends_on_a_closing_time()
    {
        var halfHour = TestCalendars.Make(London, Weekdays, "08:00", "08:30", TestCalendars.EnglandAndWales);

        Assert.Equal(Uk(2027, 6, 15, 8, 2), Start(5, true, Uk(2027, 6, 14, 8, 27), halfHour).DueAt);
        Assert.Equal(Uk(2027, 6, 16, 8, 30), Start(90, true, Uk(2027, 6, 14, 8), halfHour).DueAt);
        // Friday 28 May 2027 08:00 + 90 minutes: Friday, then Monday 31 May is a bank holiday, so Tuesday and Wednesday.
        Assert.Equal(Uk(2027, 6, 2, 8, 30), Start(90, true, Uk(2027, 5, 28, 8), halfHour).DueAt);
    }

    // ---------- Paris, New York and UTC ----------

    [Fact]
    public void Paris_hours_follow_Paris_clock_changes()
    {
        var paris = TestCalendars.Make(TestCalendars.Paris, Weekdays, "09:00", "17:00", NoHolidays);

        // Friday 26 March 2027 16:00 CET is 15:00 UTC; France moves to CEST on Sunday 28 March, so Monday 10:00 is 08:00 UTC.
        Assert.Equal(Utc(2027, 3, 29, 8), BusinessTime.Add(paris, Utc(2027, 3, 26, 15), TimeSpan.FromHours(2)));
        // Friday 29 October 2027 16:00 CEST is 14:00 UTC; back to CET on Sunday 31 October, so Monday 10:00 is 09:00 UTC.
        Assert.Equal(Utc(2027, 11, 1, 9), BusinessTime.Add(paris, Utc(2027, 10, 29, 14), TimeSpan.FromHours(2)));
    }

    [Fact]
    public void New_York_hours_follow_US_clock_changes_which_come_weeks_apart_from_the_UKs()
    {
        var newYork = TestCalendars.Make(TestCalendars.NewYork, Weekdays, "09:00", "17:00", NoHolidays);

        // The US moves to EDT on Sunday 14 March 2027, while London is still on GMT until 28 March.
        Assert.Equal(Utc(2027, 3, 15, 14), BusinessTime.Add(newYork, Utc(2027, 3, 12, 21), TimeSpan.FromHours(2)));
        Assert.True(BusinessTime.IsWorking(newYork, Utc(2027, 3, 15, 13)));
        Assert.False(BusinessTime.IsWorking(newYork, Utc(2027, 3, 12, 13)));
        // Back to EST on Sunday 7 November 2027, a week after London.
        Assert.Equal(Utc(2027, 11, 8, 15), BusinessTime.Add(newYork, Utc(2027, 11, 5, 20), TimeSpan.FromHours(2)));
    }

    [Fact]
    public void UTC_hours_never_shift()
    {
        var utc = TestCalendars.Make(TestCalendars.Utc, Weekdays, "09:00", "17:00", NoHolidays);

        Assert.Equal(Utc(2027, 3, 29, 10), BusinessTime.Add(utc, Utc(2027, 3, 26, 16), TimeSpan.FromHours(2)));
        Assert.Equal(Utc(2027, 11, 1, 10), BusinessTime.Add(utc, Utc(2027, 10, 29, 16), TimeSpan.FromHours(2)));
    }

    // ---------- Midnight ----------

    [Fact]
    public void An_instant_at_local_midnight_belongs_to_the_new_local_day()
    {
        // Tuesday 15 June 2027 00:00 BST is 23:00 UTC on Monday: it counts as Tuesday, not Monday evening.
        var midnight = Uk(2027, 6, 15, 0);
        var everyDay = TestCalendars.Make(London, Enum.GetValues<DayOfWeek>(), "00:00", "23:59", NoHolidays);
        var tuesdays = TestCalendars.Make(London, [DayOfWeek.Tuesday], "00:00", "01:00", NoHolidays);

        Assert.Equal(Utc(2027, 6, 14, 23), midnight);
        Assert.True(BusinessTime.IsWorking(everyDay, midnight));
        Assert.Equal(midnight, BusinessTime.Add(tuesdays, midnight, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromHours(1), BusinessTime.Between(tuesdays, Utc(2027, 6, 14, 12), Utc(2027, 6, 15, 12)));
        Assert.Equal(Uk(2027, 6, 15, 10), BusinessTime.Add(Seeded, midnight, TimeSpan.FromHours(1)));
    }

    [Fact]
    public void A_24_7_timer_runs_straight_through_midnight()
    {
        var clock = Start(120, false, Uk(2027, 6, 14, 23, 30), Seeded);

        Assert.Equal(Uk(2027, 6, 15, 1, 30), clock.DueAt);
        Assert.Equal(Uk(2027, 6, 15, 1), clock.AtRiskAt);
    }

    // ---------- The shortest and longest targets ----------

    [Fact]
    public void A_5_minute_target_raised_just_before_closing_on_Friday_is_due_on_Monday_morning()
    {
        var clock = Start(5, true, Uk(2027, 6, 18, 16, 57), Seeded, atRisk: 95);

        Assert.Equal(Uk(2027, 6, 21, 9, 2), clock.DueAt);
        Assert.Equal(Uk(2027, 6, 21, 9, 1).AddSeconds(45), clock.AtRiskAt); // 4m45s used
    }

    [Fact]
    public void A_90_day_business_target_runs_270_working_days_and_ends_at_closing_time()
    {
        // 129,600 minutes is 270 days of 8 hours. Counting from Monday 4 January 2027 and skipping weekends and the
        // bundled bank holidays, the 270th working day is Wednesday 26 January 2028 (and the 135th, at 50%, is
        // Thursday 15 July 2027).
        var clock = Start(129_600, true, Uk(2027, 1, 4, 9), Seeded, atRisk: 50);

        Assert.Equal(Uk(2028, 1, 26, 17), clock.DueAt);
        Assert.Equal(Uk(2027, 7, 15, 17), clock.AtRiskAt);
        Assert.Equal(TimeSpan.FromMinutes(129_600), BusinessTime.Between(Seeded, Uk(2027, 1, 4, 9), clock.DueAt!.Value));
    }

    [Fact]
    public void A_90_day_24_7_target_is_90_real_days_whatever_the_clocks_do()
    {
        // Monday 4 January 2027 09:00 GMT + 90 days = Monday 4 April 09:00 UTC, which is 10:00 BST.
        var clock = Start(129_600, false, Utc(2027, 1, 4, 9), Seeded, atRisk: 95);

        Assert.Equal(Utc(2027, 4, 4, 9), clock.DueAt);
        Assert.Equal(Utc(2027, 1, 4, 9).AddMinutes(123_120), clock.AtRiskAt);
    }

    // ---------- After the bundled holidays end (2029) ----------

    [Fact]
    public void After_the_bundled_holidays_end_only_weekends_are_skipped()
    {
        // Christmas 2029 is in the snapshot; New Year's Day 2030 isn't (the snapshot ends with 2029), so on the bundled
        // holidays alone it counts as a working day until the weekly refresh brings in 2030.
        Assert.Equal(Uk(2029, 12, 27, 10), BusinessTime.Add(Seeded, Uk(2029, 12, 24, 16), TimeSpan.FromHours(2)));
        Assert.Equal(Uk(2030, 1, 1, 10), BusinessTime.Add(Seeded, Uk(2029, 12, 31, 16), TimeSpan.FromHours(2)));
        Assert.True(BusinessTime.IsWorking(Seeded, Uk(2030, 12, 25, 12)));
    }

    [Fact]
    public void A_90_day_target_started_in_2029_runs_on_into_2030_and_fits()
    {
        // From Monday 3 December 2029 09:00: December has 21 weekdays less Christmas and Boxing Day, so 19 working
        // days; the remaining 251 are 2030 weekdays (no holidays known), and the 251st weekday of 2030 is Tuesday 17 December.
        var clock = Start(129_600, true, Uk(2029, 12, 3, 9), Seeded);

        Assert.Equal(Uk(2030, 12, 17, 17), clock.DueAt);
        Assert.True(BusinessTime.Capacity(Seeded, Uk(2029, 12, 3, 9)) >= TimeSpan.FromMinutes(129_600));
    }
}
