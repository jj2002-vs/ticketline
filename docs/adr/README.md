# Architecture decision records

Short records of the significant technical decisions in Ticketline: the context at the time, what was decided, what it costs, and what else was considered. They're written so that someone joining the project can see why the code looks the way it does before changing it. A decision that is later reversed gets a new record that supersedes the old one, rather than an edit.

| # | Decision | Status | Date |
| --- | --- | --- | --- |
| [0001](0001-minimal-apis.md) | Minimal APIs organised by feature, not MVC controllers | Accepted | 2026-12-16 |
| [0002](0002-cookie-sessions-with-identity.md) | Cookie sessions with ASP.NET Core Identity, not JWTs | Accepted | 2026-12-16 |
| [0003](0003-real-postgresql-in-tests.md) | Integration tests against a real PostgreSQL | Accepted | 2026-12-16 |
| [0004](0004-optimistic-concurrency-with-xmin.md) | Optimistic concurrency on tickets with PostgreSQL `xmin` | Accepted | 2026-12-16 |
| [0005](0005-round-robin-assignment-with-row-locks.md) | Round-robin assignment with row locks | Accepted | 2026-12-16 |
| [0006](0006-business-time-sla-engine.md) | A business-time SLA engine with a bounded look-ahead | Accepted | 2026-12-17 |
| [0007](0007-sla-sweep-per-ticket-transactions.md) | An SLA sweep with one transaction per breach | Accepted | 2026-12-16 |
| [0008](0008-bundled-bank-holidays-with-weekly-refresh.md) | UK bank holidays: a bundled snapshot plus a weekly refresh | Accepted | 2026-12-16 |
| [0009](0009-api-contract-samples.md) | API contract samples shared by backend and frontend tests | Accepted | 2026-12-17 |

Each record uses the same headings: Context, Decision, Consequences, Alternatives considered.
