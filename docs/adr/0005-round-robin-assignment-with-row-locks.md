# 0005: Round-robin assignment with row locks

- **Status:** Accepted
- **Date:** 2026-12-16

## Context

From milestone 2, each category routes new tickets to a default team, and a new ticket can be handed straight to the team member who has waited longest for one. Tickets can be raised at the same moment, and two simultaneous creations must never both pick the same person, or skip someone. Every creation for a team competes for the same few member rows, so contention is the normal case, not the exception.

## Decision

Assign inside the ticket's creation transaction, using `SELECT … FOR UPDATE` on the team's active member rows (`AssignmentService.AssignOnCreateAsync`):

- The member rows are locked ordered by `user_id`, which never changes, so every creator takes the locks in the same order and two creations can't deadlock.
- The longest-waiting eligible member (an active Agent or Admin, never-assigned first) is chosen in C# from the values returned by the locking query. A transaction that waited for the lock receives the latest committed values, but PostgreSQL doesn't re-sort rows after such a wait, so `ORDER BY last_assigned_at` in SQL could return a stale order.
- The new `last_assigned_at` stamp is taken after the locks are held, at microsecond precision, and always later than every other member's stamp. The queue order is then the order tickets were really handed out.
- The ticket stays New; the agent's **Start work** button opens it. An inactive team, a team with no eligible members, or `Tickets:AutoAssign=false` leaves the ticket unassigned in the team queue.
- The SLA clocks are created in the same transaction, on the routed team's calendar.

## Consequences

- No double assignment and no skipped turns, without retry loops. Concurrent creations for the same team queue for the few milliseconds one creation takes.
- Creations for different teams don't contend.
- The rule is easy to reason about and is tested with deliberately concurrent creations against a real database.
- Assignment ignores workload and availability: someone on holiday still gets their turn unless they're removed from the team or made inactive. A smarter policy would replace this method, not the locking.

## Alternatives considered

- **Optimistic retries on the member rows' versions.** Under load every creation in a team would collide, so retries would repeat over and over.
- **A PostgreSQL advisory lock per team.** Works, but sits outside the data it protects and is easier to get wrong.
- **A rotating counter on the team.** Breaks as soon as members join, leave or become inactive.
- **Random assignment, or agents pulling work.** Simpler, but less fair and less predictable for a support desk.
