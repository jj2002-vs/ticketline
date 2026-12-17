# 0003: Integration tests against a real PostgreSQL

- **Status:** Accepted
- **Date:** 2026-12-16

## Context

Much of Ticketline's correctness lives in the database: unique and foreign-key constraints, `xmin` concurrency tokens, `SELECT … FOR UPDATE` row locks, partial and trigram indexes, transactions spanning a ticket and its SLA clocks, and the SQL that EF Core generates from LINQ. EF Core's in-memory provider and SQLite behave differently from PostgreSQL in exactly these areas, so tests against them can pass while production fails.

## Decision

Backend integration tests run the real application in memory with `WebApplicationFactory<Program>` against a real PostgreSQL 17:

- By default, Testcontainers starts a throwaway `postgres:17-alpine` container (pulled from AWS's public mirror of the official image, because Docker Hub rate-limits shared CI runners). Setting `TICKETLINE_TEST_DATABASE` points the tests at an existing server instead.
- One factory, and so one migrated and seeded database, is shared by every test class in the `Database` collection. Tests create their own data and never depend on each other's.
- Tests that need a pristine database (startup migrations, seeding, the SLA backfill) create a scratch database and drop it afterwards.
- The few pure parts (business-time maths, the SLA rules, the priority matrix, the holiday feed parser) are plain unit tests with no database.

## Consequences

- The tests exercise the same SQL, locks and constraints as production, and they found real issues that an in-memory fake would have hidden: lock ordering, unique-index races and query translation.
- Docker must be running locally, and a full run takes about a minute rather than seconds.
- Shared-database tests must keep their data separate. The SLA sweep and auto-close accept a list of ticket IDs so tests don't act on each other's tickets.
- Cleanup has to be careful. Scratch databases are dropped without `FORCE`, because a non-superuser role can't terminate an autovacuum worker and the forced drop would fail intermittently.

## Alternatives considered

- **EF Core in-memory provider.** Fast, but it has no transactions, no row locks, no `xmin`, and doesn't translate LINQ to SQL at all.
- **SQLite.** A real SQL engine, but with different locking, types and functions, and no trigram or partial-index support matching PostgreSQL's.
- **Mocking repositories.** Tests would check the mocks, not the queries.
