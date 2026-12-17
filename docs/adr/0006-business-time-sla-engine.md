# 0006: A business-time SLA engine with a bounded look-ahead

- **Status:** Accepted
- **Date:** 2026-12-17

## Context

Milestone 2 added first-response and resolution timers per priority. Targets can count working time only (Monday to Friday 09:00–17:00 in Europe/London by default, minus UK bank holidays) or run 24/7. Timers pause while a ticket is Pending, resume, get retargeted when the priority or team changes, and must give exact due times across weekends, holidays and the spring and autumn clock changes. Admins can edit both the targets and each team's working hours.

The maths needs to be correct, fast enough to run on every ticket change and every sweep, and testable without a database or a real clock.

## Decision

- **Pure rules.** All clock behaviour (start, pause, resume, meet, stop, reopen, retarget, mark breached, at-risk) lives in `Sla/Rules/` as pure functions over an immutable `ClockSnapshot`: target, banked time, when it started running, and the due, at-risk, breached and met instants. `SlaService` and the sweep load clocks, map them to snapshots in one place (`SlaClockMapping`), apply the rules and save, all in the caller's transaction.
- **Business time from local windows.** `BusinessTime` walks day by day in the calendar's time zone and builds each working day's window in local time, then converts it to UTC. Clock changes are handled by construction: a time the clocks skip moves to the end of the gap, and a repeated time uses its first occurrence. Intervals are half-open, so a reply exactly at the due instant counts as late. Time zones are IANA IDs resolved with `TimeZoneInfo`.
- **Exact banking.** Time already used is accumulated in ticks and converted to minutes once, so many short pauses never drift by a fraction of a second.
- **A bounded look-ahead, enforced when settings are saved.** Adding working time scans at most about two years ahead (`2 × 366` days), which keeps one calculation well under a millisecond on the request path and in the sweep. `BusinessTime.Capacity` reports the working time a calendar fits in that window, less a month's margin. The SLA settings endpoints refuse any business-hours target that some calendar can't fit, and any working hours too short for the longest business-hours target. A combination that can never fall due can't be saved, so no ticket fails at run time because of one.
- **Targets are fixed per timer.** A timer takes its target, its hours (business hours or 24/7) and its at-risk share from the policy when it starts, and again when the ticket's priority changes; time already counted stays counted. Editing a policy later only affects new timers.

## Consequences

- The rules are unit-tested without a database, including seeded property tests over thousands of random calendars, dates and pause/resume histories. Examples are `Between(s, Add(s, d)) == d`, monotonicity, additivity, and that results don't depend on the input's UTC offset. Edge cases covered include clock changes, weekend holidays and substitute days, other time zones, 5-minute and 90-day targets.
- Due times are stored on the clock rows, so lists and the sweep query them with ordinary indexes instead of recomputing anything.
- Calendar edits don't move timers that are already running; their stored due times stand until the next event recalculates them.
- Only the substitute weekday is a holiday when Christmas or New Year falls at a weekend (that is what GOV.UK publishes), so a desk that works Saturdays counts a Saturday Christmas Day as a working day.
- The two-year window is an explicit limit, and the settings validation depends on it. Raising it means re-checking `Capacity` and the settings checks together.

## Alternatives considered

- **An unbounded or century-long scan.** It removes the need for save-time validation, but makes a badly configured calendar cost seconds per calculation, and that cost would land on ticket requests and the sweep.
- **Computing due times in SQL.** Hard to test, and the logic would be split between C# and the database.
- **Precomputed per-minute schedules.** Simple lookups, but large tables that must be rebuilt whenever hours or holidays change.
- **NodaTime.** A stronger date and time model, but `TimeZoneInfo` with IANA IDs on Linux handles the conversions needed here, and building windows in local time keeps the clock-change behaviour explicit.
