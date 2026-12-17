# Changelog

All notable changes to Ticketline are recorded here. Versions follow [Semantic Versioning](https://semver.org).

## [Unreleased]

### Added

- Notification emails: the requester hears when a ticket is received for them, when an agent replies, when IT is waiting for them (Pending) and when it's resolved; agents hear when a ticket is assigned to them and when the requester replies; team leads hear about SLA risks and breaches. Emails about a ticket thread together, carry `[TL-n]` in the subject and reply to the ticket's own signed address. Nobody is emailed about their own changes
- An admin **Email** page showing whether mail is on, the outbox counts and the last failure (`GET /api/admin/mail/status`)
- GreenMail, a local test mail server, in the development Compose setup and CI
- `Mail:*` and `App:PublicBaseUrl` settings (off by default)
- Live updates: the agent queue, queue counts, the open ticket, its conversation and the notifications bell refresh by themselves when someone else changes something. `GET /api/events` is a Server-Sent Events stream of small "this changed" hints (no ticket content), published only after a change commits and filtered per person: staff hear only about their own tickets and never internal notes or SLA changes, and an escalation goes only to the lead it notifies
- A "Live" / "Reconnecting…" marker in the header, and an "Updated by …" note on the open ticket when someone else changes it
- `Live:*` settings: heartbeat interval (20 s), streams per person (5) and the per-connection buffer (256 events)

### Changed

- Faster first load on slow connections: the session check starts while the scripts download, each screen's own data is requested before the navigation counts, and the admin settings screens load only when an admin opens them (prefetched on hover). On a throttled phone the queue's largest paint went from about 4.2 s to 3.1 s
- Libraries ship in their own long-cached file, so a release that only changes the app downloads about 20 KB instead of 130 KB
- Ticket lists and counts stay fresh for 15 seconds instead of refetching every time the tab regains focus; anything you change still refreshes at once
- The unused `tickets.first_responded_at` column is dropped (the met first-response SLA timer records it)
- Internal tidy-ups from a code review: shared admin page and load-error components, the largest screens split into smaller files, one API client for every screen, and a clearer ticket list query handler
- The notifications bell checks by itself every 5 minutes instead of every minute, as a fallback for the live stream
- Editing a ticket's details saves against the version editing began from, so a change someone else made meanwhile is reported as a conflict instead of being overwritten
- nginx passes `/api/events` through unbuffered with a one-hour read timeout

## [0.3.0] - 2026-12-17

M2: SLAs and queues. Teams with their own queues, round-robin assignment, business-hours SLA timers with UK bank holidays, and escalation when targets are at risk or missed.

### Added

- Teams: Service Desk, Desktop Support and Infrastructure, each the default for some categories; new tickets go to their category's team (`GET/POST/PATCH /api/teams`, `PUT/DELETE /api/teams/{id}/members/{userId}`)
- Round-robin assignment: a new ticket goes to the active agent or admin in its team who has waited longest for one, using row locks so simultaneous tickets never go to the same person (`Tickets:AutoAssign`)
- Team views in the agents' queue with open-ticket counts, a team tag on each ticket, a team filter (`teamId`) and a Team field on the ticket detail; only active teams can be chosen, and moving a ticket to a team that doesn't include its assignee unassigns it
- SLA timers for first response and resolution on every ticket, with targets per priority (P1 to P5), an at-risk share (75%), and business hours or 24/7 per priority
- Business-hours calendars: the seeded *UK – England & Wales* calendar (Monday to Friday, 09:00 to 17:00, Europe/London), with each day's window built in local time so clock changes are handled correctly
- UK bank holidays from the GOV.UK feed for England and Wales, Scotland and Northern Ireland: a bundled snapshot for 2021 to 2029 loaded at startup, plus a weekly refresh that only adds or corrects (`Holidays:*`)
- Timer rules: Pending pauses resolution only, the first public reply from an agent or admin meets first response, resolving meets resolution, reopening resumes with the time used kept, closing stops both, and a priority or team change recalculates the due times
- Existing tickets get SLA timers the first time the API starts with this version, replayed from their current priority and history; the sample tickets are played through the same timer rules
- The SLA sweep, every minute (`Sla:Sweep:*`): at-risk notifications for the team lead, and on a breach an internal note from Ticketline, a notification for the team lead and the priority raised one level (never above P1), at most once per timer and safe on several API instances
- Notifications: `GET /api/escalations` and `POST /api/escalations/{id}/acknowledge`, and a bell in the header for agents and admins with an unread count, links to the tickets and Acknowledge buttons
- SLA chips in the agents' queue ("Breached", "At risk", "Due 3h"), "At risk" and "Breached" views, a "Due soonest" sort (`sort=due`), `sla=atRisk|breached|dueToday` filters for agents, and a Service targets panel on the ticket detail
- A plain "We aim to fix this by …" line for staff on their own tickets ("Paused while we wait for your reply" when Pending), with no breach wording
- Admin settings, linked from the header for admins: Teams (add, rename, make inactive, lead and members), SLA targets per priority, and Working hours with each calendar's upcoming bank holidays (`GET/PUT /api/sla/policies`, `GET/POST/PATCH /api/calendars`, `GET /api/calendars/{id}/holidays`)
- A system user, "Ticketline", for automatic notes; it can't sign in and isn't listed with the users
- End-to-end tests for managing teams, the team queue, the notifications bell, SLA timers (queue chip, Due soonest, Service targets, first response met, Pending pausing) and the SLA settings screens
- API contract samples (`contracts/`): real responses that the backend checks its output against and the frontend type-checks and renders, so the two sides can't drift apart unnoticed
- `docs/sla.md`, explaining the timers with worked examples
- Accessibility checks in the end-to-end suite: axe tests every main screen, dialog and error state against WCAG 2.1 A and AA, in light and dark mode and at phone width

### Changed

- New tickets stay New after being auto-assigned; the agent's **Start work** button moves them to Open. Assigning a New ticket by hand still opens it
- The ticket list and detail include each ticket's team and SLA timers (staff only get the resolution timer's state and due time)
- `status` and `priority` filters on the ticket list also accept comma-separated names (`status=New,Open`). Unknown or numeric values are refused with a 400 instead of being read as a combined value
- Staff get a 400 for `sort=due`, as they already did for the `sla` filters
- Faster search, newest/oldest sorting and due-time sorting at scale: a trigram index on ticket titles (`pg_trgm`), a `(created_at, id)` index and a partial index on unmet SLA clocks. Every list endpoint stays under 15 ms at the 95th percentile with 20,000 tickets

### Security

- Requests that change data are refused (403) when the browser's `Sec-Fetch-Site` header says they came from another origin. SameSite=Strict cookies are still sent from sibling sub-domains, so a form there could otherwise acknowledge notifications or sign someone in
- A bank holidays download listing more than 20 holidays in one year for any part of the UK is treated as malformed and changes nothing, since stored holidays are never deleted

### Fixed

- A request the API can't read (a query value of the wrong type, malformed JSON) is a 400 problem response in every environment; in Development it used to come back as a 500
- Opening the notifications bell no longer crashes the app: the escalations API now returns the nested ticket the bell reads. Any page that fails shows an error message with Reload instead of a blank screen
- Delayed saves on the ticket page (team, assignee, impact, urgency, category) are no longer lost when you leave the page straight after choosing
- Dark mode: hovering a primary button made its white text too faint (4.2:1); buttons now darken on hover, and links get their own lighter hover colour
- The notifications panel closes when keyboard focus moves out of it, so it can't cover what has focus next
- On phones, "Edit details" lines up under the ticket title, and the staff view no longer leaves a large gap around "Withdraw ticket"
- SLA targets and working hours that could never fall due together (a long business-hours target on a desk open a few hours a week) are refused with a 400 when they're saved. Before, every ticket that met them failed with a 500, and one such ticket stopped the SLA sweep escalating anything after it; the sweep now logs a ticket it can't escalate and carries on
- A bank holidays range starting in the last few years before 9999 is a 400 instead of a 500
- SLA timers count paused and banked time to the tick, so many short pauses no longer drift: due times could come out a tick early, and time used that exactly reached a new (lower) target after a priority change didn't count as reaching it
- Working hours that open or close, to the second, inside the hour the clocks skip now start or stop exactly when the clocks reach the end of the gap, instead of up to a minute later
- A priority change gives each SLA timer the new priority's whole policy: target, business hours or 24/7, and at-risk share. Before, a timer kept its old hours mode, so lowering a business-hours ticket on short working hours to a long 24/7 priority failed with a 500. The sweep's priority raise does the same. Each timer now stores its at-risk share, so a later policy edit only affects new timers
- Moving a ticket to a team on other hours also banks overdue timers on the old team's hours, so their time before the move is no longer recounted on the new team's hours

## [0.2.0] - 2026-12-16

M1: core tickets. Sign-in with roles, tickets with an impact × urgency priority and status workflow, comments and internal notes, the frontend screens, end-to-end tests, and hardening from independent reviews.

### Security

- `docker-compose.yml` is now production-safe: Production mode, required database password, no demo accounts, only the web port published; local development settings moved to `compose.override.yml`
- Sign-in rate limiting per client IP and per email (`RateLimits:Login:*`), and lockout responses timed like any other failure
- Session cookie is Secure outside Development; `X-Forwarded-For`/`-Proto` honoured only from trusted proxy networks (`ForwardedHeaders:KnownNetworks`); HSTS outside Development
- Data-protection keys stored in PostgreSQL, so sessions survive restarts and scale-out
- nginx security headers (Content-Security-Policy, X-Frame-Options, nosniff, Referrer-Policy, Permissions-Policy, HSTS behind HTTPS) and hidden server version
- Text inputs reject control characters; request bodies over 1 MB are refused
- `/api/status` no longer reveals the environment outside Development
- Inter is self-hosted, so the app makes no third-party requests

### Added

- Agents can edit a ticket's title, description, affected device and location in place ("Edit details"), sending only changed fields with the ticket version; conflicts keep what was typed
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
- `/health/live` and `/health/ready` (with `/health` kept as readiness); container healthchecks and restart policies
- First admin for real deployments from configuration (`Seed:Admin:*`), idempotent and independent of demo data
- `lastActivityAt` on ticket lists; "Recently updated" now counts conversation activity without touching the ticket
- Authorization matrix test covering every endpoint, plus tests for the comment reopen retry, search escaping, paging limits and sorting
- CI: least-privilege permissions, timeouts, cancellation of superseded runs, NuGet and npm vulnerability checks, and a production-stack smoke test
- `docs/DEPLOYMENT.md`: running in production behind HTTPS, backups and upgrades

### Fixed

- Staff can no longer set or overwrite a ticket's resolution text
- Editing a Closed ticket is refused, like assigning one
- Out-of-range page numbers return 400 instead of a server error
- Sorting by priority is stable across pages
- The auto-close job closes tickets one at a time, so one conflict doesn't stop the run, and it only stops on shutdown
- Seeding is transactional, and demo users missing their role are repaired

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
