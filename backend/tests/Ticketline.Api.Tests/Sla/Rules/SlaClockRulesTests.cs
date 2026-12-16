using Ticketline.Api.Sla.Rules;
using static Ticketline.Api.Tests.Sla.Rules.RulesTestTime;

namespace Ticketline.Api.Tests.Sla.Rules;

/// <summary>
/// One SLA clock on its own: starting, pausing, meeting, breaching and target changes, in business hours
/// (Mon–Fri 09:00–17:00 UK) and 24/7. Times are UK wall-clock time unless a test says UTC.
/// </summary>
public sealed class SlaClockRulesTests
{
    private static ClockSnapshot Business(int targetMinutes, DateTimeOffset at) =>
        SlaClockRules.Start(targetMinutes, usesBusinessHours: true, atRiskPercent: 75, at, Calendar);

    private static ClockSnapshot AroundTheClock(int targetMinutes, DateTimeOffset at) =>
        SlaClockRules.Start(targetMinutes, usesBusinessHours: false, atRiskPercent: 75, at, Calendar);

    private static ClockSnapshot Pause(ClockSnapshot clock, DateTimeOffset at) => SlaClockRules.Pause(clock, at, Calendar);

    private static ClockSnapshot Resume(ClockSnapshot clock, DateTimeOffset at) => SlaClockRules.Resume(clock, at, Calendar);

    private static ClockSnapshot Meet(ClockSnapshot clock, DateTimeOffset at) => SlaClockRules.Meet(clock, at, Calendar);

    // ---- Starting ----

    [Fact]
    public void Business_clock_started_in_hours_is_due_after_the_target_and_at_risk_at_75_percent()
    {
        var clock = Business(240, Uk(6, 14, 9));

        Assert.Equal(Uk(6, 14, 9), clock.RunningSince);
        Assert.Equal(Uk(6, 14, 13), clock.DueAt);
        Assert.Equal(Uk(6, 14, 12), clock.AtRiskAt);
        Assert.Equal(0, clock.AccumulatedMinutes);
        Assert.Null(clock.BreachedAt);
        Assert.Null(clock.MetAt);
        Assert.True(clock.UsesBusinessHours);
        Assert.Equal(75, clock.AtRiskPercent);
    }

    [Fact]
    public void Business_clock_started_Friday_evening_counts_from_Monday_morning()
    {
        var clock = Business(120, Uk(6, 18, 18, 30));

        Assert.Equal(Uk(6, 21, 11), clock.DueAt);
        Assert.Equal(Uk(6, 21, 10, 30), clock.AtRiskAt);
    }

    [Fact]
    public void Business_clock_skips_a_bank_holiday()
    {
        // Fri 30 April 16:00: one hour on Friday, Monday 3 May is the Early May bank holiday, so Tuesday 10:00.
        var clock = Business(120, Uk(4, 30, 16));

        Assert.Equal(Uk(5, 4, 10), clock.DueAt);
        Assert.Equal(Uk(5, 4, 9, 30), clock.AtRiskAt);
    }

    [Fact]
    public void Business_clock_skips_the_Christmas_weekend_and_both_bank_holidays()
    {
        var clock = Business(120, Uk(12, 24, 16));

        Assert.Equal(Uk(12, 29, 10), clock.DueAt);
    }

    [Fact]
    public void Around_the_clock_counts_nights_and_weekends()
    {
        var clock = AroundTheClock(120, Uk(6, 18, 18, 30));

        Assert.Equal(Uk(6, 18, 20, 30), clock.DueAt);
        Assert.Equal(Uk(6, 18, 20), clock.AtRiskAt);
    }

    [Fact]
    public void Around_the_clock_uses_real_elapsed_time_across_the_spring_clock_change()
    {
        // 24 hours from Sat 27 March 12:00 GMT is 12:00 UTC on Sunday, which is 13:00 BST.
        var clock = AroundTheClock(1440, Utc(3, 27, 12));

        Assert.Equal(Utc(3, 28, 12), clock.DueAt);
        Assert.Equal(Uk(3, 28, 13), clock.DueAt);
        Assert.Equal(Utc(3, 28, 6), clock.AtRiskAt);
    }

    [Fact]
    public void Times_come_back_in_UTC_whatever_offset_was_passed_in()
    {
        foreach (var clock in new[] { Business(240, Uk(6, 14, 9)), AroundTheClock(240, Uk(6, 14, 9)) })
        {
            Assert.Equal(TimeSpan.Zero, clock.RunningSince!.Value.Offset);
            Assert.Equal(TimeSpan.Zero, clock.DueAt!.Value.Offset);
            Assert.Equal(TimeSpan.Zero, clock.AtRiskAt!.Value.Offset);
        }

        var met = Meet(Business(240, Uk(6, 14, 9)), Uk(6, 14, 10));
        Assert.Equal(TimeSpan.Zero, met.MetAt!.Value.Offset);
    }

    [Fact]
    public void A_custom_at_risk_percent_is_used()
    {
        var clock = SlaClockRules.Start(240, usesBusinessHours: true, atRiskPercent: 50, Uk(6, 14, 9), Calendar);

        Assert.Equal(Uk(6, 14, 11), clock.AtRiskAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-30)]
    public void A_target_must_be_positive(int target)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Business(target, Uk(6, 14, 9)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SlaClockRules.ChangeTarget(Business(240, Uk(6, 14, 9)), target, Uk(6, 14, 10), Calendar));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void The_at_risk_percent_must_be_between_1_and_100(int percent)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SlaClockRules.Start(240, usesBusinessHours: true, percent, Uk(6, 14, 9), Calendar));
    }

    // ---- Pausing and resuming ----

    [Fact]
    public void Pausing_banks_the_time_counted_and_clears_the_due_times()
    {
        var paused = Pause(Business(240, Uk(6, 14, 9)), Uk(6, 14, 10, 30));

        Assert.Equal(90, paused.AccumulatedMinutes, 6);
        Assert.Null(paused.RunningSince);
        Assert.Null(paused.DueAt);
        Assert.Null(paused.AtRiskAt);
        Assert.Equal(ClockState.Paused, SlaClockRules.StateOf(paused, Uk(6, 14, 15)));
    }

    [Fact]
    public void Pause_over_a_weekend_moves_the_due_time_by_the_working_time_lost()
    {
        var clock = Business(240, Uk(6, 18, 15));
        Assert.Equal(Uk(6, 21, 11), clock.DueAt);

        clock = Pause(clock, Uk(6, 18, 16));
        clock = Resume(clock, Uk(6, 21, 10));

        Assert.Equal(60, clock.AccumulatedMinutes, 6);
        Assert.Equal(Uk(6, 21, 10), clock.RunningSince);
        Assert.Equal(Uk(6, 21, 13), clock.DueAt);
        Assert.Equal(Uk(6, 21, 12), clock.AtRiskAt);
    }

    [Fact]
    public void Pause_overnight_only_loses_the_working_time_it_covered()
    {
        var clock = Business(240, Uk(6, 14, 16));
        Assert.Equal(Uk(6, 15, 12), clock.DueAt);

        clock = Pause(clock, Uk(6, 14, 16, 30));
        clock = Resume(clock, Uk(6, 15, 10));

        Assert.Equal(30, clock.AccumulatedMinutes, 6);
        Assert.Equal(Uk(6, 15, 13, 30), clock.DueAt);
        Assert.Equal(Uk(6, 15, 12, 30), clock.AtRiskAt);
    }

    [Fact]
    public void Pause_and_resume_both_out_of_hours_leaves_the_due_time_alone()
    {
        var clock = Business(240, Uk(6, 14, 16));

        clock = Pause(clock, Uk(6, 14, 18));
        clock = Resume(clock, Uk(6, 15, 8));

        Assert.Equal(60, clock.AccumulatedMinutes, 6);
        Assert.Equal(Uk(6, 15, 12), clock.DueAt);
    }

    [Fact]
    public void Several_pauses_within_a_minute_add_up_exactly()
    {
        var clock = Business(240, Uk(6, 14, 9));

        clock = Pause(clock, Uk(6, 14, 9, 0, 10));
        clock = Resume(clock, Uk(6, 14, 9, 0, 20));
        clock = Pause(clock, Uk(6, 14, 9, 0, 30));
        clock = Resume(clock, Uk(6, 14, 9, 0, 50));

        // Paused for 10 s + 20 s, so due 30 s later than 13:00.
        Assert.Equal(20.0 / 60, clock.AccumulatedMinutes, 9);
        Near(Uk(6, 14, 13, 0, 30), clock.DueAt);
        Near(Uk(6, 14, 12, 0, 30), clock.AtRiskAt);
    }

    [Fact]
    public void Around_the_clock_pause_loses_exactly_the_paused_wall_time()
    {
        var clock = AroundTheClock(1440, Utc(3, 27, 12));

        clock = Pause(clock, Utc(3, 27, 18));
        clock = Resume(clock, Utc(3, 28, 6));

        Assert.Equal(360, clock.AccumulatedMinutes, 6);
        Assert.Equal(Utc(3, 29, 0), clock.DueAt);
        Assert.Equal(Utc(3, 28, 18), clock.AtRiskAt);
    }

    [Fact]
    public void Pausing_a_paused_clock_and_resuming_a_running_one_change_nothing()
    {
        var running = Business(240, Uk(6, 14, 9));
        var paused = Pause(running, Uk(6, 14, 10));

        Assert.Same(paused, Pause(paused, Uk(6, 14, 11)));
        Assert.Same(running, Resume(running, Uk(6, 14, 11)));
    }

    [Fact]
    public void Pausing_after_the_due_time_keeps_the_breach_at_the_due_time()
    {
        var clock = Pause(Business(60, Uk(6, 14, 9)), Uk(6, 14, 11));

        Assert.Equal(Uk(6, 14, 10), clock.BreachedAt);
        Assert.Equal(120, clock.AccumulatedMinutes, 6);
        Assert.Equal(ClockState.Breached, SlaClockRules.StateOf(clock, Uk(6, 14, 12)));
    }

    [Fact]
    public void Resuming_a_clock_with_no_time_left_breaches_at_the_resume()
    {
        var paused = Business(60, Uk(6, 14, 9)) with
        {
            AccumulatedMinutes = 60,
            RunningSince = null,
            DueAt = null,
            AtRiskAt = null,
        };

        var resumed = Resume(paused, Uk(6, 15, 10));

        Assert.Equal(Uk(6, 15, 10), resumed.DueAt);
        Assert.Equal(Uk(6, 15, 10), resumed.BreachedAt);
    }

    // ---- Meeting ----

    [Fact]
    public void Meeting_in_time_records_the_time_taken_and_stops_the_clock()
    {
        var met = Meet(Business(240, Uk(6, 14, 9)), Uk(6, 14, 10, 15));

        Assert.Equal(Uk(6, 14, 10, 15), met.MetAt);
        Assert.Equal(75, met.AccumulatedMinutes, 6);
        Assert.Null(met.RunningSince);
        Assert.Null(met.BreachedAt);
        Assert.Equal(Uk(6, 14, 13), met.DueAt); // kept for history
        Assert.Equal(ClockState.Met, SlaClockRules.StateOf(met, Uk(6, 21, 9)));
    }

    [Fact]
    public void Meeting_late_stamps_the_breach_at_the_due_time()
    {
        var met = Meet(Business(60, Uk(6, 14, 9)), Uk(6, 14, 11));

        Assert.Equal(Uk(6, 14, 10), met.BreachedAt);
        Assert.Equal(Uk(6, 14, 11), met.MetAt);
        Assert.Equal(120, met.AccumulatedMinutes, 6);
        Assert.Equal(ClockState.Met, SlaClockRules.StateOf(met, Uk(6, 14, 12)));
    }

    [Fact]
    public void Meeting_again_changes_nothing()
    {
        var met = Meet(Business(240, Uk(6, 14, 9)), Uk(6, 14, 10));

        Assert.Same(met, Meet(met, Uk(6, 14, 11)));
        Assert.Same(met, Pause(met, Uk(6, 14, 11)));
        Assert.Same(met, Resume(met, Uk(6, 14, 11)));
        Assert.Same(met, SlaClockRules.ChangeTarget(met, 60, Uk(6, 14, 11), Calendar));
        Assert.Same(met, SlaClockRules.MarkBreachedIfDue(met, Uk(6, 15, 9)));
    }

    [Fact]
    public void Meeting_a_paused_clock_keeps_the_banked_time_and_doesnt_breach()
    {
        // Paused (ticket Pending) at 10:00 with an hour used, then resolved the next afternoon.
        var clock = Pause(Business(240, Uk(6, 14, 9)), Uk(6, 14, 10));

        var met = Meet(clock, Uk(6, 15, 15));

        Assert.Equal(Uk(6, 15, 15), met.MetAt);
        Assert.Equal(60, met.AccumulatedMinutes, 6);
        Assert.Null(met.BreachedAt);
    }

    // ---- Stopping (ticket closed while this clock is unmet) ----

    [Fact]
    public void A_stopped_clock_never_breaches_afterwards()
    {
        var stopped = SlaClockRules.Stop(Business(60, Uk(6, 14, 9)), Uk(6, 14, 9, 30), Calendar);

        var swept = SlaClockRules.MarkBreachedIfDue(stopped, Uk(6, 21, 9));

        Assert.Null(swept.BreachedAt);
        Assert.Null(swept.MetAt);
        Assert.Equal(30, swept.AccumulatedMinutes, 6);
        Assert.Equal(ClockState.Paused, SlaClockRules.StateOf(swept, Uk(6, 21, 9)));
    }

    [Fact]
    public void Stopping_an_overdue_clock_keeps_the_breach_at_the_due_time()
    {
        var stopped = SlaClockRules.Stop(Business(60, Uk(6, 14, 9)), Uk(6, 14, 11), Calendar);

        Assert.Equal(Uk(6, 14, 10), stopped.BreachedAt);
        Assert.Null(stopped.MetAt);
    }

    // ---- Reopening ----

    [Fact]
    public void Reopening_after_resolved_clears_met_and_resumes_with_the_elapsed_time_kept()
    {
        var met = Meet(Business(240, Uk(6, 14, 9)), Uk(6, 14, 11));
        Assert.Equal(120, met.AccumulatedMinutes, 6);

        var reopened = SlaClockRules.Reopen(met, Uk(6, 16, 10), Calendar);

        Assert.Null(reopened.MetAt);
        Assert.Equal(120, reopened.AccumulatedMinutes, 6);
        Assert.Equal(Uk(6, 16, 10), reopened.RunningSince);
        Assert.Equal(Uk(6, 16, 12), reopened.DueAt);
        Assert.Equal(Uk(6, 16, 11), reopened.AtRiskAt);
        Assert.Null(reopened.BreachedAt);
        Assert.Equal(ClockState.Running, SlaClockRules.StateOf(reopened, Uk(6, 16, 10, 30)));
    }

    [Fact]
    public void Reopening_keeps_a_breach_from_before()
    {
        var metLate = Meet(Business(60, Uk(6, 14, 9)), Uk(6, 14, 11));

        var reopened = SlaClockRules.Reopen(metLate, Uk(6, 16, 10), Calendar);

        Assert.Equal(Uk(6, 14, 10), reopened.BreachedAt);
        Assert.Null(reopened.MetAt);
        Assert.Equal(ClockState.Breached, SlaClockRules.StateOf(reopened, Uk(6, 16, 10)));
    }

    [Fact]
    public void Reopening_a_stopped_clock_resumes_it()
    {
        var stopped = SlaClockRules.Stop(Business(240, Uk(6, 14, 9)), Uk(6, 14, 10), Calendar);

        var reopened = SlaClockRules.Reopen(stopped, Uk(6, 15, 9), Calendar);

        Assert.Equal(Uk(6, 15, 12), reopened.DueAt);
    }

    // ---- Target changes (priority changed) ----

    [Fact]
    public void Priority_change_keeps_the_elapsed_time_and_recalculates_the_due_time()
    {
        var clock = Business(480, Uk(6, 14, 9));

        var changed = SlaClockRules.ChangeTarget(clock, 240, Uk(6, 14, 10), Calendar);

        Assert.Equal(240, changed.TargetMinutes);
        Assert.Equal(60, changed.AccumulatedMinutes, 6);
        Assert.Equal(Uk(6, 14, 10), changed.RunningSince);
        Assert.Equal(Uk(6, 14, 13), changed.DueAt);
        Assert.Equal(Uk(6, 14, 12), changed.AtRiskAt);
        Assert.Null(changed.BreachedAt);
    }

    [Fact]
    public void Priority_change_to_a_longer_target_pushes_the_due_time_out()
    {
        var clock = Business(240, Uk(6, 14, 9));

        var changed = SlaClockRules.ChangeTarget(clock, 480, Uk(6, 14, 10), Calendar);

        Assert.Equal(Uk(6, 14, 17), changed.DueAt);
        Assert.Equal(Uk(6, 14, 15), changed.AtRiskAt);
    }

    [Fact]
    public void Priority_change_past_the_new_target_breaches_immediately()
    {
        var clock = Business(480, Uk(6, 14, 9));

        var changed = SlaClockRules.ChangeTarget(clock, 120, Uk(6, 14, 13), Calendar);

        Assert.Equal(Uk(6, 14, 13), changed.BreachedAt);
        Assert.Equal(240, changed.AccumulatedMinutes, 6);
        Assert.Equal(ClockState.Breached, SlaClockRules.StateOf(changed, Uk(6, 14, 13)));
        Assert.Equal(TimeSpan.FromMinutes(-120), SlaClockRules.Remaining(changed, Uk(6, 14, 13), Calendar));
    }

    [Fact]
    public void Priority_change_into_the_at_risk_zone_is_at_risk_straight_away()
    {
        var clock = Business(480, Uk(6, 14, 9));

        // Two hours used out of a new 150-minute target: past 75%, not yet due.
        var changed = SlaClockRules.ChangeTarget(clock, 150, Uk(6, 14, 11), Calendar);

        Assert.Equal(Uk(6, 14, 11), changed.AtRiskAt);
        Assert.Equal(Uk(6, 14, 11, 30), changed.DueAt);
        Assert.True(SlaClockRules.IsAtRiskDue(changed, Uk(6, 14, 11)));
    }

    [Fact]
    public void Priority_change_on_a_paused_clock_below_its_elapsed_time_breaches_at_the_change()
    {
        var paused = Pause(Business(480, Uk(6, 14, 9)), Uk(6, 14, 12));

        var changed = SlaClockRules.ChangeTarget(paused, 120, Uk(6, 14, 14), Calendar);

        Assert.Equal(Uk(6, 14, 14), changed.BreachedAt);
        Assert.Null(changed.RunningSince);
        Assert.Null(changed.DueAt);
    }

    [Fact]
    public void Priority_change_on_a_paused_clock_with_time_left_just_swaps_the_target()
    {
        var paused = Pause(Business(480, Uk(6, 14, 9)), Uk(6, 14, 10));

        var changed = SlaClockRules.ChangeTarget(paused, 240, Uk(6, 14, 14), Calendar);
        var resumed = Resume(changed, Uk(6, 15, 9));

        Assert.Null(changed.BreachedAt);
        Assert.Equal(Uk(6, 15, 12), resumed.DueAt);
    }

    [Fact]
    public void Priority_change_after_the_old_due_time_keeps_the_original_breach_time()
    {
        var clock = Business(60, Uk(6, 14, 9));

        var changed = SlaClockRules.ChangeTarget(clock, 480, Uk(6, 14, 11), Calendar);

        Assert.Equal(Uk(6, 14, 10), changed.BreachedAt);
        Assert.Equal(Uk(6, 14, 17), changed.DueAt);
    }

    [Fact]
    public void Priority_change_keeps_the_clock_in_its_hours_mode()
    {
        var clock = AroundTheClock(240, Uk(6, 18, 15));

        var changed = SlaClockRules.ChangeTarget(clock, 480, Uk(6, 18, 16), Calendar);

        Assert.False(changed.UsesBusinessHours);
        Assert.Equal(Uk(6, 18, 23), changed.DueAt);
    }

    // ---- Breaching ----

    [Fact]
    public void Breach_is_stamped_at_the_due_time_when_the_sweep_runs_late()
    {
        var clock = Business(60, Uk(6, 14, 9));

        Assert.Same(clock, SlaClockRules.MarkBreachedIfDue(clock, Uk(6, 14, 9, 59)));

        var swept = SlaClockRules.MarkBreachedIfDue(clock, Uk(6, 14, 15));

        Assert.Equal(Uk(6, 14, 10), swept.BreachedAt);
        Assert.Equal(Uk(6, 14, 10), swept.DueAt);
        Assert.NotNull(swept.RunningSince); // still running: it can be met late
    }

    [Fact]
    public void Breach_after_weekend_downtime_is_stamped_at_the_business_due_time()
    {
        var clock = Business(60, Uk(6, 18, 16, 30));

        var swept = SlaClockRules.MarkBreachedIfDue(clock, Uk(6, 21, 12));

        Assert.Equal(Uk(6, 21, 9, 30), swept.BreachedAt);
    }

    [Fact]
    public void Breach_is_stamped_once()
    {
        var swept = SlaClockRules.MarkBreachedIfDue(Business(60, Uk(6, 14, 9)), Uk(6, 14, 10));

        Assert.Equal(Uk(6, 14, 10), swept.BreachedAt);
        Assert.Same(swept, SlaClockRules.MarkBreachedIfDue(swept, Uk(6, 14, 16)));
    }

    [Fact]
    public void A_paused_clock_doesnt_breach()
    {
        var paused = Pause(Business(60, Uk(6, 14, 9)), Uk(6, 14, 9, 30));

        Assert.Same(paused, SlaClockRules.MarkBreachedIfDue(paused, Uk(6, 21, 9)));
    }

    // ---- At risk ----

    [Fact]
    public void At_risk_from_75_percent_until_the_due_time()
    {
        var clock = Business(240, Uk(6, 14, 9));

        Assert.False(SlaClockRules.IsAtRiskDue(clock, Uk(6, 14, 11, 59)));
        Assert.True(SlaClockRules.IsAtRiskDue(clock, Uk(6, 14, 12)));
        Assert.True(SlaClockRules.IsAtRiskDue(clock, Uk(6, 14, 12, 59)));
        Assert.False(SlaClockRules.IsAtRiskDue(clock, Uk(6, 14, 13))); // breached instead
    }

    [Fact]
    public void At_risk_for_a_24_7_clock_counts_the_night()
    {
        var clock = AroundTheClock(240, Uk(6, 14, 22));

        Assert.Equal(Uk(6, 15, 1), clock.AtRiskAt);
        Assert.True(SlaClockRules.IsAtRiskDue(clock, Uk(6, 15, 1, 30)));
    }

    [Fact]
    public void Paused_met_and_breached_clocks_are_not_at_risk()
    {
        var clock = Business(240, Uk(6, 14, 9));

        Assert.False(SlaClockRules.IsAtRiskDue(Pause(clock, Uk(6, 14, 12, 30)), Uk(6, 14, 12, 45)));
        Assert.False(SlaClockRules.IsAtRiskDue(Meet(clock, Uk(6, 14, 12, 30)), Uk(6, 14, 12, 45)));
        Assert.False(SlaClockRules.IsAtRiskDue(clock with { BreachedAt = Uk(6, 14, 12) }, Uk(6, 14, 12, 45)));
    }

    // ---- State and time left ----

    [Fact]
    public void State_follows_the_clock()
    {
        var clock = Business(240, Uk(6, 14, 9));

        Assert.Equal(ClockState.Running, SlaClockRules.StateOf(clock, Uk(6, 14, 12, 30)));
        Assert.Equal(ClockState.Breached, SlaClockRules.StateOf(clock, Uk(6, 14, 13))); // due, sweep not run yet
        Assert.Equal(ClockState.Paused, SlaClockRules.StateOf(Pause(clock, Uk(6, 14, 10)), Uk(6, 14, 15)));
        Assert.Equal(ClockState.Met, SlaClockRules.StateOf(Meet(clock, Uk(6, 14, 10)), Uk(6, 14, 15)));
    }

    [Fact]
    public void Remaining_counts_down_and_goes_negative_when_overdue()
    {
        var clock = Business(240, Uk(6, 14, 9));

        Assert.Equal(TimeSpan.FromMinutes(180), SlaClockRules.Remaining(clock, Uk(6, 14, 10), Calendar));
        Assert.Equal(TimeSpan.FromMinutes(-60), SlaClockRules.Remaining(clock, Uk(6, 14, 14), Calendar));
    }

    [Fact]
    public void Remaining_on_a_business_clock_ignores_the_night()
    {
        var clock = Business(240, Uk(6, 14, 16));

        Assert.Equal(TimeSpan.FromMinutes(180), SlaClockRules.Remaining(clock, Uk(6, 14, 23), Calendar));
        Assert.Equal(TimeSpan.FromMinutes(180), SlaClockRules.Remaining(clock, Uk(6, 15, 9), Calendar));
    }

    [Fact]
    public void Remaining_is_frozen_while_paused_and_once_met()
    {
        var clock = Business(240, Uk(6, 14, 9));

        var paused = Pause(clock, Uk(6, 14, 10));
        Assert.Equal(TimeSpan.FromMinutes(180), SlaClockRules.Remaining(paused, Uk(6, 15, 15), Calendar));

        var met = Meet(clock, Uk(6, 14, 11));
        Assert.Equal(TimeSpan.FromMinutes(120), SlaClockRules.Remaining(met, Uk(6, 21, 15), Calendar));
    }
}
