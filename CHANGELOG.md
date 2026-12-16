# Changelog

All notable changes to Ticketline are recorded here. Versions follow [Semantic Versioning](https://semver.org).

## [Unreleased]

### Added

- End-to-end browser tests with Playwright (`e2e/`): sign-in for each role, a ticket's full life across staff and agent, internal notes hidden from staff, and access to other people's tickets; run in CI against the Docker Compose stack
- Sample data for Development: 13 realistic tickets with conversations and internal notes across every status and priority, plus six more demo staff accounts; only seeded into a database with no tickets (`Seed:SampleTickets`)

- Sign-in with ASP.NET Core Identity: `POST /api/auth/login`, `POST /api/auth/logout` and `GET /api/auth/me`, using an HttpOnly, SameSite=Strict session cookie
- Staff, Agent and Admin roles with authorization policies; every endpoint requires sign-in unless marked otherwise
- Account lockout after five failed sign-ins, with the same response for unknown emails and wrong passwords
- `GET /api/users` for admins
- First EF Core migration (users and roles, snake_case tables) applied automatically in Development
- Demo accounts for each role in Development
- Integration tests for sign-in, sessions, lockout and role checks; tests can use an existing PostgreSQL via `TICKETLINE_TEST_DATABASE`
- Tickets API: raise, list (filters, search, sorting, paging), view, edit, assign and change status
- Priority from an impact × urgency matrix (P1 Critical to P5 Planning); staff set urgency, agents assess impact
- Status workflow New → Open → Pending → Resolved → Closed, with role rules and required resolution notes
- Resolved tickets close automatically after 7 days (hourly background job)
- Optimistic concurrency on tickets using PostgreSQL's `xmin`: conflicting edits get 409
- Seven built-in categories, `GET /api/categories` and `GET /api/agents`
- Ticket references like `TL-1001`; enums sent as names in JSON
- Comments and internal notes: `GET`/`POST /api/tickets/{id}/comments`, `PATCH`/`DELETE /api/tickets/{id}/comments/{commentId}`
- Internal notes are only visible to agents and admins; staff can only post public replies on their own tickets
- Authors can edit and delete their own comments; admins can delete anyone's. Deleted comments stay in the thread without their text
- A staff reply on a Pending ticket reopens it; closed tickets' conversations are frozen
- Each comment says whether the viewer can edit or delete it, so the frontend can show the right buttons
- Frontend screens in the "clean & minimal" style: sign-in (with demo accounts in development), a split-view ticket queue, ticket detail with actions and the conversation, and a new-ticket form
- Queue views for agents (All open, Assigned to me, Unassigned, Pending, Resolved, Closed) and staff (their own open, resolved and closed tickets), with live counts
- Search, view and sort kept in the URL; narrow screens show the list and the ticket one at a time
- Light and dark themes that follow the system setting
- Frontend tests with Vitest and Testing Library, run in CI

### Changed

- Postgres, Node and nginx images now come from AWS's public mirror of Docker's official images, because Docker Hub's pull limits were failing CI
- Testcontainers' clean-up container (Ryuk) is turned off in CI, where runners are discarded after each job
- Dependabot groups updates into one pull request per ecosystem and skips major upgrades that would move off .NET 10

## [0.1.0] - 2026-12-16

### Added

- ASP.NET Core 10 API with `/api/status` and a `/health` check that tests the PostgreSQL connection
- EF Core with the Npgsql provider, ready for the first tables in M1
- React + TypeScript frontend showing live API and database status
- Docker Compose setup for the database, API and frontend (nginx forwards API calls)
- Integration tests with xUnit, WebApplicationFactory and Testcontainers
- GitHub Actions CI for backend tests, frontend lint/build and Docker image builds
- Dependabot for NuGet, npm, Docker and GitHub Actions updates
