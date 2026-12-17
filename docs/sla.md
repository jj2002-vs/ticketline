# How SLA timers work

This is the detail behind the [SLAs section of the README](../README.md#slas): what starts, pauses and stops each timer, how business time is counted, where bank holidays come from, and how escalation stays correct when several things happen at once.

## Two timers per ticket

| Timer | Starts | Met by |
| --- | --- | --- |
| **First response** | When the ticket is raised | The first public reply from an agent or admin. Internal notes, staff replies and Ticketline's own notes don't count. |
| **Resolution** | When the ticket is raised | Resolving the ticket |

Each timer keeps its target (in minutes), whether it counts business hours or runs 24/7, its at-risk share, the time used so far, and its due and at-risk times. All three settings come from the SLA policy for the ticket's priority when the timer starts, and again whenever the priority changes:

| Priority | First response | Resolution | At risk at | Counts |
| --- | --- | --- | --- | --- |
| P1 Critical | 15 min | 4 h | 75% | Business hours |
| P2 High | 1 h | 8 h | 75% | Business hours |
| P3 Medium | 4 h | 24 h | 75% | Business hours |
| P4 Low | 8 h | 40 h | 75% | Business hours |
| P5 Planning | 16 h | 80 h | 75% | Business hours |

These are the seeded values; admins change them under **Admin settings → SLA targets** (or `PUT /api/sla/policies/{priority}`). Targets run from 5 minutes to 90 days, first response can't be longer than resolution, and the at-risk share is 50% to 95%. A business-hours target also has to fit into about two years of every calendar's working hours (90 days of minutes suits a full working week, not a desk open one morning a week), and working hours too short for the longest business-hours target are refused in the same way; otherwise a ticket counted on them could never be given a due time. An edit applies to timers that start afterwards. Timers already running keep the target, hours and at-risk share they started with, so changing a policy never makes existing tickets breach, or stop being late, retrospectively. The one exception is a ticket whose priority then changes (by hand or by a breach): its timers take the current policy for the new priority (target, business hours or 24/7, and at-risk share), keeping the time already used.

## States

```mermaid
stateDiagram-v2
    [*] --> Running: ticket raised
    Running --> AtRisk: at-risk share used
    Running --> Paused: Pending (resolution only)
    AtRisk --> Paused: Pending (resolution only)
    Paused --> Running: back to Open
    Running --> Breached: due time passes
    AtRisk --> Breached: due time passes
    Running --> Met: reply or resolve
    AtRisk --> Met: reply or resolve
    Paused --> Met: resolved while Pending
    Breached --> Met: met late
    Met --> Running: resolution reopened
    Running --> Stopped: closed, or resolved before a reply
    AtRisk --> Stopped: closed, or resolved before a reply
    Paused --> Stopped: closed
    Breached --> Stopped: closed, or resolved before a reply
    Stopped --> Running: first response, ticket reopened
    Stopped --> [*]
    Met --> [*]
```

- **Running:** counting towards the due time.
- **At risk:** still running, but it has used its policy's share of the target (75% by default).
- **Paused:** not counting. Only the resolution timer pauses, and only while the ticket is Pending (waiting for the requester). A paused timer has no due time until it resumes.
- **Breached:** the due time has passed without the target being met. A breached timer keeps counting until it's met or stopped, and stays breached (even while paused).
- **Met:** the target was reached. A timer that was met after its due time shows as "Met late".
- **Stopped:** frozen without being met, because the ticket was closed, or because it was resolved before anyone replied (first response only). A stopped timer that had already breached still says when.

## What each ticket event does

| Ticket event | First response | Resolution |
| --- | --- | --- |
| Raised | Starts | Starts |
| Agent's or admin's first public reply | Met | No change |
| Internal note, a staff reply, or a note from Ticketline | No change | No change |
| New → Open (Start work, or assigned by hand) | No change | No change |
| Moved to Pending | No change | Paused |
| Pending → Open (an agent, or a staff reply) | No change | Resumes |
| Resolved | Stopped, if not already met | Met |
| Reopened (Resolved → Open) | Resumes, if it was stopped | Resumes, keeping the time already used |
| Closed | Stopped, if not met | Stopped, if not met |
| Priority changed (impact or urgency) | New priority's target, hours and at-risk share; time used kept | New priority's target, hours and at-risk share; time used kept |
| Moved to another team | Time so far kept, counted on the old team's hours (overdue timers too); the rest counts on the new team's | Time so far kept, counted on the old team's hours (overdue timers too); the rest counts on the new team's |

Time used before a priority change stays counted the way it was (business hours or 24/7); from the change on, the timer counts the new policy's way. So a business-hours ticket lowered to a 24/7 priority counts round the clock from then on, and vice versa. When a priority change leaves a timer with more time used than its new target, it's breached straight away, stamped at the time of the change. A pause, resume or team move that happens after a timer's due time stamps the breach in the same way. The ticket change itself never escalates: the next sweep does that, like any other breach. A met timer only shows "Met late" if it was met after its due time; Ticketline doesn't escalate it after the fact.

## Business time

A business-hours timer only counts time inside the team's working windows. The seeded calendar is *UK – England & Wales*: Monday to Friday, 09:00 to 17:00, Europe/London time, skipping England and Wales bank holidays. Admins can add other calendars (for example Scotland's bank holidays, or a Saturday desk) under **Admin settings → Working hours** and choose one per team.

Each day's window is built in the calendar's own time zone and only then converted to UTC. So when the clocks go forward in March or back in October, the desk still opens at 09:00 local time, and the stored UTC times stay correct. Hours that open or close inside the hour the clocks skip (01:00–02:00 UK time on the March change day) open or close when the clocks reach the end of it, 02:00; in the hour that repeats in October, the first time round counts. Windows are half-open (`[09:00, 17:00)`), so a ticket raised at exactly 17:00 starts counting the next working morning, and a target that runs out exactly at closing time is due at 17:00, not the next day. The same half-open rule applies to due times: a timer is due *at* its due time, so a reply or resolution at exactly that instant counts as late (and a timer reaches its at-risk point at exactly its at-risk time).

A 24/7 timer ignores the calendar and counts real elapsed time, so the 23- and 25-hour days when the clocks change come out right automatically.

### Worked examples

All in the seeded calendar.

**A P3 ticket raised on Friday afternoon.** Raised Friday 15 January 2027 at 16:30.

- First response (4 hours): 30 minutes on Friday, then 3 hours 30 from 09:00 on Monday, so it's due **Monday 18 January, 12:30**. It's at risk from 11:30 (3 of its 4 hours used).
- Resolution (24 hours, three working days): 30 minutes on Friday, 8 hours each on Monday and Tuesday, then 7 hours 30 on Wednesday, so it's due **Wednesday 20 January, 16:30**. It's at risk from Wednesday 10:30 (18 of its 24 hours used).

**A P2 ticket over Christmas.** Raised Thursday 24 December 2026 at 15:00.

- First response (1 hour): due the same day at **16:00**.
- Resolution (8 hours): 2 hours on Thursday. Friday 25 December (Christmas Day) and Monday 28 December (the Boxing Day substitute day) are bank holidays, and the weekend doesn't count, so the remaining 6 hours run from 09:00 on Tuesday: due **Tuesday 29 December, 15:00**.

**A P4 ticket that waits for the requester.** Raised Monday 11 January 2027 at 10:00; resolution target 40 hours, so first due Monday 18 January at 10:00. The agent's first reply, on Monday at 11:00, meets first response well inside its 8 hours.

- On Tuesday at 12:00 the agent asks a follow-up question and sets the ticket to Pending. It has used 10 hours (7 on Monday, 3 on Tuesday). The resolution timer pauses.
- The requester answers on Thursday at 14:00, which moves the ticket back to Open. The remaining 30 hours run from then: 3 on Thursday, 8 each on Friday, Monday and Tuesday, and 3 on Wednesday. It's now due **Wednesday 20 January, 12:00**, 18 business hours later than before, exactly the business time it spent paused.

**A 24/7 P1 timer across the spring clock change.** Raised Sunday 28 March 2027 at 00:30 GMT with a 4-hour target. The clocks go forward at 01:00, so 4 real hours later is 04:30 UTC, which the wall clock shows as **05:30 BST**.

## UK bank holidays

Bank holidays come from the [GOV.UK bank holidays feed](https://www.gov.uk/bank-holidays.json), which lists England and Wales, Scotland and Northern Ireland separately. Each calendar names the list it follows.

- **A snapshot ships with the app.** It covers 2021 to 2029 for all three lists, and the API loads it into the database at startup, after migrations. A fresh install, or one with no internet access, has the right holidays from the first start.
- **A weekly refresh** downloads the feed (first about a minute after startup, then every 7 days) and adds anything new, such as a one-off holiday announced for a royal event. Rows are matched on list and date, so running it twice changes nothing.
- **It only adds or corrects.** Holidays are never deleted, titles are only updated on rows that came from GOV.UK, and a failed or malformed download leaves the stored holidays exactly as they were. A download listing more than 20 holidays in one year for any part of the UK counts as malformed, since nowhere has close to that many and keeping them would take those days out of the calendars for good.
- **Calendars pick up changes straight away.** Working calendars are cached for up to an hour, but newly downloaded holidays and edited working hours clear the cache immediately.
- **Known limitation: weekend desks on Christmas Day and New Year's Day.** When 25 December or 1 January falls on a Saturday or Sunday, GOV.UK lists only the substitute weekday as the bank holiday, not the day itself. A calendar that works weekends therefore counts that Saturday or Sunday as a normal working day. There's no screen for adding extra holidays yet.
- **Stored due times don't move.** A timer that's already running keeps its stored due time until something recalculates it (a pause and resume, a priority or team change). New holidays and edited working hours apply to timers that start, or are recalculated, afterwards.

Turn the refresh off with `Holidays:Enabled: false` (the bundled snapshot still loads). The other settings are in the [deployment guide](DEPLOYMENT.md#settings-reference).

Contains public sector information licensed under the [Open Government Licence v3.0](https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/).

## The sweep: at risk and breaches

Ticket events move timers forward when someone does something. Time passing on its own is handled by the **SLA sweep**, a background job that runs every minute (`Sla:Sweep:IntervalSeconds`) on every API instance.

Each run:

1. **At risk.** Finds running timers past their at-risk time but not yet due, and records an at-risk notification for the team's lead (no note is added to the ticket). Agents see an "At risk" chip whether or not the sweep has run yet.
2. **Breached.** Finds timers past their due time that haven't been met. For each one, in a single transaction, it:
   - stamps the breach at the **due time**, not the time the sweep noticed it, so an API that was down overnight still records when the target was really missed;
   - raises the ticket's priority one level: urgency up one step, or impact if urgency is already High, never above P1. Any other unmet timer, paused ones included, takes on the new priority's target, hours and at-risk share, keeping the time it has used. If that puts it past its new target, it breaches too and gets its own single raise when the sweep reaches it;
   - records the breach (with the priority before and after) and notifies the team lead;
   - adds an internal note from **Ticketline**, for example "SLA breached: first response was due 13:00. Priority raised from P3 Medium to P2 High." (times are UK time, with the date added if it was an earlier day; a P1 ticket's note says "Priority is already P1 Critical, so it stays there.")

Resolved and Closed tickets are skipped. A ticket that was fixed late shows "Met late" on its timer but isn't escalated afterwards. If a sweep runs late, it records the breach rather than an out-of-date at-risk warning.

Notifications appear in the bell in the header for the person notified, who (or an admin) can acknowledge them. If the team has no lead, the breach is still recorded, noted on the ticket and raises the priority, but nobody gets a notification.

## Running safely in parallel

Several API instances can sweep at the same time, and agents can be changing tickets while they do. These rules keep the outcome the same as if everything happened one at a time:

- **Each escalation can only exist once.** Escalations are unique per ticket, timer and kind (at risk or breached), enforced by a database index. A second sweep trying to record the same one gets a duplicate, which is caught and skipped, so a timer escalates (and raises the priority) at most once.
- **A breach locks its ticket.** The breach transaction starts with `SELECT … FOR UPDATE` on the ticket row, so two sweeps reaching the same ticket queue up instead of both raising its priority. Ticket changes that move timers lock the ticket row before reading its timers, the same order, so a sweep and an edit can't deadlock.
- **The breach stamp is conditional.** It only applies if the timer is still unmet, unbreached and has the due time the sweep read. If an agent resolved the ticket or changed its priority in the meantime, the stale breach is dropped.
- **Edit clashes are retried, then deferred.** If the ticket's version changed between reading and saving, the sweep retries once. After that, or after a deadlock, it leaves the breach for the next run a minute later.
- **One stuck ticket can't hold up the rest.** If escalating a ticket fails for any other reason, the sweep logs a warning, leaves that breach for the next run and carries on with the others.
- **Small batches.** Each run reads timers in batches of 50 and handles at most 40 batches per phase, so one breach's transaction stays short and a large backlog is worked through over a few runs.

## Performance

The queue, the SLA views and the sweep were measured against a database of 20,000 tickets: two years of history, 600 open, SLA timers on everything from the last six months (11,000), 60,000 comments and 2,800 escalations. Three indexes, added in the `PerformanceIndexes` migration, keep the cost tied to open work rather than to how much history has built up:

| Index | Serves | Query time at 20,000 tickets |
| --- | --- | --- |
| `ix_tickets_title_trgm`: a trigram (GIN) index on the title, from PostgreSQL's `pg_trgm` extension | Search, which matches anywhere in the title (`ILIKE '%term%'`) | 10–11 ms → 1–2 ms |
| `ix_tickets_created_at_id`: `(created_at, id)` | Newest-first and oldest-first lists, such as the closed history and a staff member's full list | 8 ms → under 1 ms |
| `ix_sla_clocks_ticket_id_unmet`: timers not yet met | "Due soonest" | 3.6 ms → 2 ms |

The sweep looks for tickets that are New, Open or Pending, rather than ones that aren't Resolved or Closed. The meaning is the same, but PostgreSQL can then use the status index instead of reading every ticket on every run (4 ms → 1 ms per batch).

Everything else, including each SLA filter, a ticket and its conversation, notifications and auto-assignment, already used existing indexes and runs in under 2 ms. Measured over HTTP on a shared two-core machine, every list, search and ticket request answered within 15 ms at the 95th percentile.

`pg_trgm` ships with PostgreSQL and is a trusted extension, so the database owner can install it without superuser rights. The migration runs `CREATE EXTENSION IF NOT EXISTS pg_trgm`. Search terms shorter than three characters still work but don't use the index.
