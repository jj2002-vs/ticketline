# 0007: An SLA sweep with one transaction per breach

- **Status:** Accepted
- **Date:** 2026-12-16

## Context

Ticket events move SLA timers, but nothing happens on a ticket at the moment a timer runs out. Something has to notice that time has passed and act. A breach adds an internal note, notifies the team lead and raises the priority one level, at most once per timer. That work races with people editing the same ticket, and possibly with a second API instance doing the same sweep.

## Decision

A hosted service (`SlaSweepService`) runs `SlaSweep.RunOnceAsync` every minute by default (`Sla:Sweep:IntervalSeconds`):

- **Breaches first, then at-risk.** A timer that is already overdue gets a breach, not a stale at-risk warning. Candidates are read 50 at a time, oldest first, with at most 40 batches per phase, so a large backlog can't make one sweep run indefinitely.
- **One short transaction per breach.** It locks the ticket row first (`SELECT … FOR UPDATE`), which is the same order the ticket endpoints use (ticket, then clocks), so the two queue rather than deadlock. Then it stamps the breach with a conditional update: only if the clock is still unmet, unbreached and has the due time that was read. Then the priority raise, the retargeting of the ticket's other unmet timer, the escalation row and the note all save together.
- **Once-only guarantees in the database.** Escalations have a unique index on (ticket, clock, kind). A duplicate insert, from a second sweep or after a crash, is caught and ignored, and the breach stamp still commits.
- **Contention and failures are deferred, not fatal.** An edit clash is retried once with fresh data. A deadlock, a repeated clash or any other failure on one ticket is logged and left for the next sweep, so one bad ticket can't stop the breaches behind it.
- **Scope.** Resolved and Closed tickets are skipped; a late fix isn't escalated after the fact. At-risk escalations notify the lead but add no note and change no priority. Notes come from a dedicated system user that can't sign in.

## Consequences

- Safe to run on several instances at once, or with a slow sweep overlapping the next: each timer is escalated at most once and its priority raised at most once.
- Escalations can lag the due time by up to one interval (a minute by default). The breach is still stamped at the real due time, so the record is exact.
- An agent with the ticket open when the sweep raises its priority gets a 409 on their next save and a reload (see [0004](0004-optimistic-concurrency-with-xmin.md)).
- The sweep is one more background process to understand, and it's covered by its own tests: concurrent sweeps, deferral, late sweeps, the once-per-timer rule and the note text.

## Alternatives considered

- **One transaction for the whole sweep.** Holds locks on many tickets at once and lets one failure roll back everything.
- **Working out breaches only when tickets are read.** It shows the right state, but nothing would ever notify the lead or raise the priority.
- **Database triggers or `pg_cron`.** Moves business rules into SQL, away from the tested C# rules.
- **A job scheduler (Hangfire, Quartz) or a message queue.** More infrastructure than a single periodic query needs. The design keeps the option open because the sweep is already safe to run in parallel.
