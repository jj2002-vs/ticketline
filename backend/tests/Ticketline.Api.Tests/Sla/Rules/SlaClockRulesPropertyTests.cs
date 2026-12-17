using Ticketline.Api.Sla;
using Ticketline.Api.Sla.Rules;

namespace Ticketline.Api.Tests.Sla.Rules;

/// <summary>
/// One clock driven through random sequences of pauses, resumes, meets, reopens, target changes and sweeps, on random
/// calendars, checked after every step against a simple model that counts whole ticks. Due, at-risk and breach times
/// must match the model to the tick, however many times the clock stops and starts.
/// </summary>
public sealed class SlaClockRulesPropertyTests
{
    private const long TicksPerMinute = TimeSpan.TicksPerMinute;

    private enum Step { Pause, Resume, Meet, Reopen, ChangeTarget, Sweep }

    [Fact]
    public void Random_clock_histories_match_a_tick_exact_model()
    {
        PropertyCheck.ForAll("clock histories match the model", rng =>
        {
            var calendar = TestCalendars.All[rng.Next(TestCalendars.All.Count)];
            var businessHours = rng.Next(4) != 0;
            var atRiskPercent = rng.Next(3) switch { 0 => 50, 1 => 95, _ => rng.Next(50, 96) };
            var now = Gen.Instant(rng, calendar);
            var model = new Model(calendar.Calendar, businessHours, atRiskPercent, Gen.TargetMinutes(rng, calendar, businessHours));
            var clock = SlaClockRules.Start(model.TargetMinutes, businessHours, atRiskPercent, now, calendar.Calendar);
            model.Start(now);
            var history = new List<string> { $"start {calendar.Name}, {(businessHours ? "business hours" : "24/7")}, target {model.TargetMinutes} min, at risk {atRiskPercent}%, at {calendar.Describe(now)}" };
            Compare(model, clock, now, calendar, history);

            var steps = rng.Next(10) == 0 ? rng.Next(50, 150) : rng.Next(1, 25);
            for (var i = 0; i < steps; i++)
            {
                now = Gen.Later(rng, now);
                var step = (Step)rng.Next(6);
                var newTarget = Gen.TargetMinutes(rng, calendar, businessHours);
                history.Add(step == Step.ChangeTarget ? $"{step} to {newTarget} min at {calendar.Describe(now)}" : $"{step} at {calendar.Describe(now)}");

                clock = step switch
                {
                    Step.Pause => SlaClockRules.Pause(clock, now, calendar.Calendar),
                    Step.Resume => SlaClockRules.Resume(clock, now, calendar.Calendar),
                    Step.Meet => SlaClockRules.Meet(clock, now, calendar.Calendar),
                    Step.Reopen => SlaClockRules.Reopen(clock, now, calendar.Calendar),
                    Step.ChangeTarget => SlaClockRules.ChangeTarget(clock, newTarget, now, calendar.Calendar),
                    _ => SlaClockRules.MarkBreachedIfDue(clock, now),
                };
                switch (step)
                {
                    case Step.Pause: model.Pause(now); break;
                    case Step.Resume: model.Resume(now); break;
                    case Step.Meet: model.Meet(now); break;
                    case Step.Reopen: model.Reopen(now); break;
                    case Step.ChangeTarget: model.ChangeTarget(newTarget, now); break;
                    default: model.Sweep(now); break;
                }

                Compare(model, clock, now, calendar, history);
            }
        });
    }

    [Fact]
    public void A_clock_paused_and_resumed_many_times_loses_exactly_the_paused_working_time()
    {
        PropertyCheck.ForAll("many pause and resume cycles", rng =>
        {
            var calendar = TestCalendars.All[rng.Next(TestCalendars.All.Count)];
            var start = Gen.Instant(rng, calendar);
            var target = Gen.TargetMinutes(rng, calendar, usesBusinessHours: true);
            var clock = SlaClockRules.Start(target, usesBusinessHours: true, 75, start, calendar.Calendar);
            var now = start;
            var paused = TimeSpan.Zero;

            var cycles = rng.Next(8) == 0 ? 100 : rng.Next(1, 20);
            for (var cycle = 0; cycle < cycles; cycle++)
            {
                var pauseAt = now.AddTicks(rng.NextInt64(0, TimeSpan.TicksPerMinute));
                var resumeAt = pauseAt.AddTicks(rng.NextInt64(0, TimeSpan.TicksPerMinute));
                clock = SlaClockRules.Resume(SlaClockRules.Pause(clock, pauseAt, calendar.Calendar), resumeAt, calendar.Calendar);
                paused += BusinessTime.Between(calendar.Calendar, pauseAt, resumeAt);
                now = resumeAt;
            }

            if (clock.BreachedAt is null)
            {
                var expected = BusinessTime.Add(calendar.Calendar, start, TimeSpan.FromMinutes(target) + paused);
                Expect.Equal(expected, clock.DueAt, () => $"{calendar.Name}: target {target} min from {calendar.Describe(start)}, paused for {paused}");
            }
        });
    }

    private static void Compare(Model model, ClockSnapshot clock, DateTimeOffset now, TestCalendar calendar, List<string> history)
    {
        string Describe() => string.Join(Environment.NewLine, history.TakeLast(12));

        Expect.Equal(model.TargetMinutes, clock.TargetMinutes, () => $"target{Environment.NewLine}{Describe()}");
        Expect.Equal(model.RunningSince, clock.RunningSince, () => $"running since{Environment.NewLine}{Describe()}");
        Expect.That(Math.Abs((clock.AccumulatedMinutes * TicksPerMinute) - model.BankedTicks) < 0.5,
            () => $"banked {clock.AccumulatedMinutes} min, model {model.BankedTicks} ticks{Environment.NewLine}{Describe()}");
        Expect.Equal(model.DueAt, clock.DueAt, () => $"due at{Environment.NewLine}{Describe()}");
        Expect.Equal(model.AtRiskAt, clock.AtRiskAt, () => $"at risk at{Environment.NewLine}{Describe()}");
        Expect.Equal(model.BreachedAt, clock.BreachedAt, () => $"breached at{Environment.NewLine}{Describe()}");
        Expect.Equal(model.MetAt, clock.MetAt, () => $"met at{Environment.NewLine}{Describe()}");

        var state = model.MetAt is not null ? ClockState.Met
            : model.BreachedAt is not null || (model.DueAt is { } due && now >= due) ? ClockState.Breached
            : model.RunningSince is null ? ClockState.Paused
            : ClockState.Running;
        Expect.Equal(state, SlaClockRules.StateOf(clock, now), () => $"state{Environment.NewLine}{Describe()}");

        var elapsed = model.BankedTicks + (model.RunningSince is { } since ? model.Counted(since, now) : 0);
        Expect.Equal(TimeSpan.FromTicks((model.TargetMinutes * TicksPerMinute) - elapsed), SlaClockRules.Remaining(clock, now, calendar.Calendar),
            () => $"remaining{Environment.NewLine}{Describe()}");
    }

    /// <summary>The rules as plain bookkeeping in whole ticks, written from docs/sla.md rather than from the code.</summary>
    private sealed class Model(WorkingCalendar calendar, bool businessHours, int atRiskPercent, int targetMinutes)
    {
        public int TargetMinutes { get; private set; } = targetMinutes;
        public long BankedTicks { get; private set; }
        public DateTimeOffset? RunningSince { get; private set; }
        public DateTimeOffset? DueAt { get; private set; }
        public DateTimeOffset? AtRiskAt { get; private set; }
        public DateTimeOffset? BreachedAt { get; private set; }
        public DateTimeOffset? MetAt { get; private set; }

        public long Counted(DateTimeOffset from, DateTimeOffset to) =>
            to <= from ? 0 : businessHours ? BusinessTime.Between(calendar, from, to).Ticks : (to - from).Ticks;

        public void Start(DateTimeOffset now) => Run(now);

        public void Pause(DateTimeOffset now)
        {
            if (MetAt is not null || RunningSince is not { } since) return;
            BreachIfDue(now);
            BankedTicks += Counted(since, now);
            (RunningSince, DueAt, AtRiskAt) = (null, null, null);
        }

        public void Resume(DateTimeOffset now)
        {
            if (MetAt is not null || RunningSince is not null) return;
            Run(now);
            BreachIfDue(now);
        }

        public void Meet(DateTimeOffset now)
        {
            if (MetAt is not null) return;
            BreachIfDue(now);
            if (RunningSince is { } since) BankedTicks += Counted(since, now);
            RunningSince = null;
            MetAt = now; // due and at-risk times are kept for the record
        }

        public void Reopen(DateTimeOffset now)
        {
            if (MetAt is not null)
            {
                (MetAt, RunningSince, DueAt, AtRiskAt) = (null, null, null, null);
            }
            Resume(now);
        }

        public void ChangeTarget(int minutes, DateTimeOffset now)
        {
            if (MetAt is not null) return;
            BreachIfDue(now);
            if (RunningSince is { } since)
            {
                BankedTicks += Counted(since, now);
                TargetMinutes = minutes;
                Run(now);
                BreachIfDue(now);
                return;
            }

            TargetMinutes = minutes;
            if (BreachedAt is null && BankedTicks >= minutes * TicksPerMinute) BreachedAt = now;
        }

        public void Sweep(DateTimeOffset now) => BreachIfDue(now);

        private void Run(DateTimeOffset now)
        {
            RunningSince = now;
            DueAt = After(now, (TargetMinutes * TicksPerMinute) - BankedTicks);
            AtRiskAt = After(now, (TargetMinutes * atRiskPercent * (TicksPerMinute / 100)) - BankedTicks);
        }

        private void BreachIfDue(DateTimeOffset now)
        {
            if (MetAt is null && BreachedAt is null && DueAt is { } due && now >= due) BreachedAt = due;
        }

        private DateTimeOffset After(DateTimeOffset from, long ticks) =>
            ticks <= 0 ? from : businessHours ? BusinessTime.Add(calendar, from, TimeSpan.FromTicks(ticks)) : from.AddTicks(ticks);
    }
}
