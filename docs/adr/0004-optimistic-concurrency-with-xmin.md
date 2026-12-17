# 0004: Optimistic concurrency on tickets with PostgreSQL `xmin`

- **Status:** Accepted
- **Date:** 2026-12-16

## Context

Several people can act on one ticket at once: two agents editing details, a requester replying while an agent changes the status, or the SLA sweep raising the priority while an agent has the ticket open. Without a check, the last save silently overwrites the others. Edits are short and conflicts are rare, so blocking everyone else for the length of an edit would be the wrong trade.

## Decision

Use optimistic concurrency on the `tickets` table with PostgreSQL's `xmin` system column, which changes on every update of the row:

- `Ticket.Version` (a `uint`) is mapped to `xmin` with `IsRowVersion()`, so it needs no extra column or trigger.
- Every ticket response includes `version`. Every change (edit details, assign, change status) sends back the version it was based on, and the endpoint sets it as the original value before saving.
- A mismatch raises `DbUpdateConcurrencyException`, which becomes a 409 Conflict problem response: "Someone else updated this ticket while you were editing it. Reload it and try again."
- The frontend reloads the ticket on a 409 and tells the person. Inline edits are debounced so one person's quick changes don't conflict with each other.
- Server-side writers that race with people retry with fresh data instead of failing: the SLA sweep retries once, and a staff reply that reopens a Pending ticket retries up to twice.

Where contention is expected rather than rare, row locks are used instead: see [0005](0005-round-robin-assignment-with-row-locks.md) and [0007](0007-sla-sweep-per-ticket-transactions.md).

## Consequences

- Lost updates are impossible on tickets, at no storage cost and with no schema change.
- Every client write must carry the version it read. Requests without a current version get a 409 even if the change wouldn't have clashed.
- Any update to the row changes the version, including the sweep's priority raise or an agent's reply that touches `updated_at`. An agent who has a ticket open when that happens gets a 409 and a reload, which is the intended behaviour.
- `xmin` is PostgreSQL-specific; moving to another database would need a real version column.

## Alternatives considered

- **Last write wins.** Simplest, but silently loses changes.
- **A `rowversion`-style column maintained by the application.** Portable, but duplicates what PostgreSQL already provides.
- **`ETag` and `If-Match` headers.** More RESTful, but more plumbing on both sides for the same guarantee. A version field in the body was simpler for this client.
- **Pessimistic locks held during an edit.** Blocks other people for as long as someone has a form open.
