# Architecture

This document describes how Ticketline is put together: the moving parts, how a request flows through them, and how the code is organised. It describes the code as it stands at the end of milestone 2 (teams, auto-assignment and SLAs). The reasoning behind the larger decisions is recorded separately in [`adr/`](adr/README.md), and the SLA rules are explained in depth in [`sla.md`](sla.md).

## System overview

Ticketline is a single-page React app served by nginx, an ASP.NET Core API and a PostgreSQL database, run together with Docker Compose. The browser only ever talks to one origin: nginx serves the built app and forwards `/api` and `/health` to the API, so the API needs no CORS configuration. During development the Vite dev server does the same job, proxying `/api` and `/health` to the API on port 5080.

```mermaid
flowchart LR
    user["Browser<br/>Staff, agents, admins"]

    subgraph compose["Docker Compose"]
        subgraph web["web: nginx"]
            spa["Built React app<br/>(static files)"]
            proxy["Reverse proxy<br/>/api and /health"]
            events["/api/events<br/>unbuffered, 1 h timeout"]
        end

        subgraph api["api: ASP.NET Core 10"]
            endpoints["Minimal API endpoints"]
            bus["ILiveEvents<br/>in-process bus"]
            autoclose["AutoCloseService<br/>hourly"]
            sweep["SlaSweepService<br/>every 60 s"]
            refresh["HolidayRefreshService<br/>weekly"]
        end

        db[("db: PostgreSQL 17")]
    end

    govuk["GOV.UK<br/>bank-holidays.json"]

    user -- "HTTPS, one origin" --> spa
    user -- "fetch /api/..." --> proxy
    user -- "EventSource /api/events" --> events
    proxy --> endpoints
    events --> bus
    endpoints -- "after commit" --> bus
    sweep -- "after commit" --> bus
    autoclose -- "after commit" --> bus
    endpoints --> db
    autoclose --> db
    sweep --> db
    refresh --> db
    refresh -- "HTTPS GET, 10 s timeout, 1 MB cap" --> govuk
```

| Part | Responsibility |
| --- | --- |
| **nginx** (`frontend/nginx.conf`) | Serves the hashed build output (cached for a year) and the app shell (always revalidated). Forwards `/api/` and the health endpoints to the API with `X-Forwarded-For`/`-Proto`. Adds the security headers: a strict Content-Security-Policy (`default-src 'self'`, no inline scripts or styles, `frame-ancestors 'none'`), `X-Frame-Options`, `nosniff`, `Referrer-Policy`, `Permissions-Policy`, `Cross-Origin-Opener-Policy`, and HSTS when the request came in over HTTPS. Hides its version and caps request bodies at 1 MB. |
| **API** (`backend/src/Ticketline.Api`) | All business rules: sign-in, tickets, comments, teams and assignment, SLA timers, notifications and admin settings. JSON over HTTP, with errors as RFC 9457 problem details. |
| **PostgreSQL** | The only store: Identity users and roles, tickets, comments, teams, SLA clocks and policies, calendars, bank holidays, escalations and the ASP.NET Core data-protection keys. |
| **Live updates** (`Live/`) | Code that changes a ticket publishes a small event to an in-process bus after its transaction commits. `GET /api/events` streams events to each open tab as Server-Sent Events, filtered per connection (see [Live updates](#live-updates)). |
| **Background services** | Hosted inside the API process. Auto-close closes tickets that have been Resolved for 7 days. The SLA sweep marks timers at risk or breached and escalates. The holiday refresh downloads the GOV.UK feed once a week and adds or corrects holidays. |

## Request flows

### Raising a ticket

Creating a ticket routes it to a team, picks an agent and starts both SLA timers, all inside one database transaction (`TicketEndpoints.CreateAsync`, `AssignmentService`, `SlaService`).

```mermaid
sequenceDiagram
    autonumber
    actor Staff
    participant Web as nginx
    participant API as TicketEndpoints
    participant Assign as AssignmentService
    participant Sla as SlaService
    participant DB as PostgreSQL

    Staff->>Web: POST /api/tickets (title, description, category, urgency)
    Web->>API: forwarded with the session cookie
    API->>API: validate input, priority = impact x urgency (impact starts Low)
    API->>DB: BEGIN
    API->>Assign: AssignOnCreateAsync(ticket)
    Assign->>DB: read the category's default team
    Assign->>DB: SELECT team_members ... ORDER BY user_id FOR UPDATE
    Note over Assign,DB: concurrent creations for the same team queue here
    Assign->>Assign: pick the active agent who has waited longest
    Assign->>Assign: stamp last_assigned_at, assign (ticket stays New)
    API->>Sla: OnCreatedAsync(ticket)
    Sla->>DB: read the SLA policy for the priority
    Sla->>Sla: due times on the team's working calendar
    API->>DB: INSERT ticket, two sla_clocks, member update
    API->>DB: COMMIT (releases the member locks)
    API-->>Staff: 201 Created with the ticket detail
```

The member rows are locked in a fixed order (`user_id`), so two creations can never deadlock, and the longest-waiting member is chosen in C# from the freshly locked values rather than with `ORDER BY last_assigned_at` (see [ADR 0005](adr/0005-round-robin-assignment-with-row-locks.md)). The SLA clocks are saved by the same `SaveChangesAsync` as the ticket, so a ticket can never exist without its timers.

### The SLA sweep escalating a breach

The sweep (`SlaSweep`, run by `SlaSweepService` every 60 seconds) handles each breach in its own short transaction.

```mermaid
sequenceDiagram
    autonumber
    participant Svc as SlaSweepService
    participant Sweep as SlaSweep
    participant DB as PostgreSQL

    Svc->>Sweep: RunOnceAsync(now)
    Sweep->>DB: find unmet clocks past due, oldest first, 50 at a time
    loop each breached clock
        Sweep->>DB: BEGIN
        Sweep->>DB: SELECT ... FROM tickets WHERE id = @id FOR UPDATE
        Sweep->>DB: UPDATE sla_clocks SET breached_at = due WHERE still unmet, unbreached and due unchanged
        alt no row updated
            Sweep->>DB: ROLLBACK (paused, retargeted or stamped by someone else)
        else stamped
            Sweep->>Sweep: raise priority one level (urgency first, never above P1)
            Sweep->>Sweep: retarget the ticket's other unmet clock, keeping time used
            Sweep->>DB: INSERT escalation (unique per ticket, clock, kind) for the team lead
            Sweep->>DB: INSERT internal note from the system user
            Sweep->>DB: COMMIT
        end
    end
    Sweep->>DB: then at-risk clocks: INSERT escalation, no note, no priority change
```

Locking the ticket row first gives the same lock order as the ticket endpoints (ticket, then clocks), so a sweep and an agent's edit queue up rather than deadlock. Running two sweeps at once (two API instances, or one slow sweep overlapping the next) is safe: the conditional update and the unique escalation index make each escalation happen at most once per timer (see [ADR 0007](adr/0007-sla-sweep-per-ticket-transactions.md)). A ticket that fails to escalate is logged and skipped until the next run, so it can't hold up the breaches behind it.

### Live updates

The live stream tells open browsers that something changed; it never carries the change itself, so the REST endpoints stay the only place data is read and authorised.

```mermaid
sequenceDiagram
    autonumber
    participant Staff as Staff browser
    participant API as API endpoint
    participant DB as PostgreSQL
    participant Bus as ILiveEvents
    participant Agent as Agent browser (EventSource)

    Agent->>API: GET /api/events (cookie)
    API-->>Agent: 200 text/event-stream, ": connected"
    Staff->>API: POST /api/tickets
    API->>DB: BEGIN … INSERT ticket, clocks … COMMIT
    API->>Bus: Publish(ticket.created, requester, actor)
    Bus-->>Agent: data: {"kind":"ticket.created","ticketId":1014,"actorName":"Priya Shah",…}
    Agent->>Agent: invalidate lists and counts (debounced 250 ms)
    Agent->>API: GET /api/tickets?… (refetch)
```

- **Events are hints.** Each carries only an id, kind, ticket id, actor id and name, a time and, for `ticket.updated`, which kinds of field changed. No titles, bodies or email addresses.
- **Who receives what.** Agents and admins receive every ticket and comment event and SLA changes. Staff receive events only for tickets they raised, and never internal-note comments or SLA changes. An escalation event goes only to the lead it notifies.
- **Only committed work.** Events are published after `SaveChanges` and the commit succeed; a 409, a refusal or a rolled-back transaction publishes nothing.
- **Back-pressure.** Each connection has a bounded queue (256 events). When it's full the oldest event is dropped and the connection is sent `resync`, which makes the browser refetch everything. A heartbeat comment every 20 seconds keeps idle streams open through proxies; each person can have 5 streams open at once (one per tab), and a sixth gets a 429.
- **Single instance.** The bus is in-process. Running several API instances would need a shared backplane behind `ILiveEvents`, such as PostgreSQL `LISTEN/NOTIFY` after commit.

### Ticket status

The allowed moves live in `TicketWorkflow`. Every status change also goes through `SlaService`, which pauses, resumes, meets or stops the timers.

```mermaid
stateDiagram-v2
    [*] --> New: raised (staff or agent)
    New --> Open: agent starts work or assigns by hand
    New --> Pending: agent
    Open --> Pending: agent, waiting for the requester
    Pending --> Open: agent, or a reply from the requester
    New --> Resolved: agent, with a resolution
    Open --> Resolved: agent, with a resolution
    Pending --> Resolved: agent, with a resolution
    Resolved --> Open: requester reopens, or agent
    Resolved --> Closed: requester confirms, or 7 days pass
    New --> Closed: withdrawn, or closed with a reason
    Open --> Closed: withdrawn, or closed with a reason
    Pending --> Closed: withdrawn, or closed with a reason
    Closed --> [*]
```

Staff can reopen a Resolved ticket, confirm a fix, or withdraw their own ticket at any point; every other move is for agents and admins. Resolving, or closing without resolving first, needs a written resolution. Pending pauses only the resolution timer; Resolved meets it; Closed stops both.

## Backend

### Structure

The API is one ASP.NET Core project organised by feature rather than by layer:

| Folder | Contents |
| --- | --- |
| `Auth/` | Sign-in, sign-out and current-user endpoints; Identity and cookie setup; roles and policies; sign-in rate limiting; proxy, HSTS and cross-origin protections |
| `Tickets/` | The `Ticket` and `TicketComment` entities, the priority matrix, the status workflow, request and response contracts, ticket and comment endpoints, auto-close |
| `Teams/` | Teams and members, round-robin assignment, team endpoints, demo team seeding |
| `Sla/` | Working calendars and business time, SLA policies and clocks, `SlaService` (moves clocks with ticket events), the sweep, escalations, admin settings endpoints, the system user |
| `Sla/Rules/` | Pure SLA rules with no database access: `ClockSnapshot`, `SlaClockRules`, `SlaTransitions`, `BreachEscalation` |
| `Sla/Holidays/` | The GOV.UK feed client and parser, the bundled snapshot, the weekly refresh |
| `Users/` | `AppUser` and the user and agent listing endpoints |
| `Data/` | `TicketlineDbContext`, migrations, startup preparation and seeders |
| `Errors/`, `Health/` | Problem-details helpers, the bad-request handler, the database health check |

Endpoints are minimal APIs. Each feature has a `Map…Endpoints` extension method that creates a route group (for example `/api/tickets`), applies authorisation per route, and maps handlers that are plain static methods. Handlers take their dependencies as parameters and return `TypedResults` with an explicit `Results<…>` union, so every possible response is visible in the method signature and in the OpenAPI document (served at `/openapi/v1.json` in Development). Enums travel as names, request bodies are capped at 1 MB, and requests the framework can't read become 400 problem responses in every environment.

The SLA logic is split in two. `Sla/Rules/` holds pure functions over an immutable `ClockSnapshot` (start, pause, resume, meet, retarget, mark breached), which are unit-tested without a database, including seeded property tests over thousands of random histories. `SlaService` and `SlaSweep` load clocks, map them to snapshots (`SlaClockMapping` is the only place the two shapes meet), apply the rules and save. `BusinessTime` turns a working calendar plus bank holidays into due times, building each day's window in local time so clock changes are handled correctly.

### Data access

There is one `TicketlineDbContext`, which extends `IdentityDbContext` so users and roles live alongside the domain tables. The model is configured in code, with snake_case table and column names (`EFCore.NamingConventions`). Points worth knowing:

- **Optimistic concurrency on tickets.** `Ticket.Version` maps to PostgreSQL's `xmin` system column. Clients send back the version they read; a stale one gets a 409 Conflict instead of silently overwriting someone else's change ([ADR 0004](adr/0004-optimistic-concurrency-with-xmin.md)).
- **Row locks where contention is expected.** Round-robin assignment and the SLA paths use `SELECT … FOR UPDATE` (`TicketRowLock`, `AssignmentService`) rather than optimistic retries.
- **Indexes for the hot paths.** Partial indexes on unmet SLA clocks for the sweep and the due-time sort, a `(created_at, id)` index for newest/oldest paging, a trigram GIN index (`pg_trgm`) on titles for search, and a unique index on escalations per (ticket, clock, kind) that doubles as the once-only guard.
- **Migrations at startup.** `PrepareDatabaseAsync` applies pending migrations when `Database:MigrateOnStartup` is set, loads the bundled bank holidays into an empty table, ensures the system user exists and gives SLA clocks to any open ticket that lacks them. It then seeds the configured admin and, in Development, the demo accounts, teams and sample tickets.

### Time

Nothing reads the system clock directly. A `TimeProvider` is registered as a singleton and injected wherever "now" matters: ticket timestamps, SLA due times, the sweep, auto-close and the background timers (`PeriodicTimer` takes the same provider). Tests replace it with a controllable clock, so SLA behaviour across business hours, weekends and clock changes is tested deterministically.

## Frontend

The frontend is a React 19 and TypeScript app built with Vite.

- **Routing** (`router.tsx`, React Router). `/login` is public. Everything else sits under `RequireAuth` and the `AppShell` frame (header, navigation, notifications bell). `/tickets` is a split view: the queue on the left, and the selected ticket (`/tickets/:ticketId`) or the new-ticket form (`/tickets/new`) on the right. `/admin/*` is wrapped in `RequireAdmin` and an admin layout with Teams, SLA targets and Working hours pages. A page that throws shows an error inside the frame, so the navigation keeps working.
- **Server state** (TanStack Query). All API data is cached and refetched through queries keyed by resource. The shared client retries only network failures and 5xx responses, at most twice, and a 401 from any query or mutation clears the cached current user, which sends the person back to sign-in. A live stream (`live/useLiveEvents.ts`, an `EventSource` on `/api/events` opened once in `AppShell`) turns server events into query invalidations, so lists, counts, the open ticket, its conversation and the bell refresh by themselves; it reconnects with growing waits and refetches everything after a gap. The bell also checks every 5 minutes and when the tab regains focus, in case the stream is down.
- **Auth** (`auth/AuthProvider.tsx`). The current user is a query (`/api/auth/me`) with no expiry; signing in or out updates it and clears every other cached query, so one person's data never shows up for the next.
- **API layer** (`api/`). One `request()` function handles JSON, the cookie, keep-alive requests for saves sent as the page closes, and turns problem-details responses into an `ApiError` with per-field messages. `api/types.ts` describes every response shape and is checked against real API samples (see Testing).
- **Feature folders** (`features/`). `tickets/` (list, detail, new), `teams/`, `sla/` (chips, service-targets panel, the staff due line), `escalations/` (the bell) and `settings/` (SLA targets and working hours). Shared pieces live in `components/`, including `useDeferredSave`, which debounces inline edits but sends any pending change straight away when the page or ticket is left.
- **Styling and accessibility.** Plain CSS with custom properties, light and dark themes from `prefers-color-scheme`, a self-hosted Inter font (the CSP allows nothing from other origins), and screens checked with axe in the end-to-end suite.

## Authentication and security

| Concern | How it's handled |
| --- | --- |
| Sessions | ASP.NET Core Identity issues an encrypted `ticketline.auth` cookie: HttpOnly, SameSite=Strict, Secure outside Development, 8-hour sliding expiry. The API answers 401 and 403 rather than redirecting ([ADR 0002](adr/0002-cookie-sessions-with-identity.md)). |
| Authorisation | A fallback policy requires a signed-in user on every endpoint unless it opts out (`/api/status`, the health checks, sign-in and sign-out). Roles are Staff, Agent and Admin, with `AgentOrAdmin` and `Admin` policies on routes. An authorisation-matrix test checks every route against its expected access. |
| Staff isolation | Staff queries are filtered to `requester_id = current user` before any other filter, other people's tickets return 404, internal notes are never sent to staff, and staff get only the resolution timer's state and due time. |
| Cross-origin writes | SameSite=Strict still sends the cookie from a sibling sub-domain, so any request other than GET, HEAD or OPTIONS whose `Sec-Fetch-Site` header is not `same-origin` or `none` is refused with 403. JSON endpoints also reject form content types. |
| Sign-in abuse | A fixed-window limit per client IP (10 a minute by default) on the sign-in endpoint, a per-email limit (5 a minute) checked in the handler, Identity lockout after 5 failures, and a 10-character password minimum. |
| Proxies | `X-Forwarded-For` and `-Proto` are trusted only from configured networks (private ranges by default), so clients can't spoof the IP the rate limiter uses. HSTS outside Development. |
| Keys | Data-protection keys are stored in PostgreSQL, so sessions survive restarts and work across several API instances. |
| Outbound | The only outbound call is the GOV.UK holiday feed: a configured URL, 10-second timeout, 1 MB response cap, strict parsing, and a feed with an implausible number of holidays is rejected without changing anything. |

## Testing

| Layer | Count | What it covers |
| --- | --- | --- |
| Backend (xUnit) | 820 tests | Mostly integration tests: the real app in memory with `WebApplicationFactory`, against a real PostgreSQL started by Testcontainers (or `TICKETLINE_TEST_DATABASE`). Endpoints, authorisation for every route, concurrency, migrations and seeding, the sweep, the holiday refresh, and the live stream read the way a browser reads it (who receives which events, nothing for uncommitted changes, connection limits). Pure unit and seeded property tests for business time and the SLA rules. |
| Frontend (Vitest) | 347 tests | Screens rendered in jsdom with Testing Library and a mocked API, driven by labels, roles and button names. |
| Contract samples | 16 JSON files | Real API responses in `contracts/`. A backend test regenerates them from a scripted working morning and fails if any shape drifts; the frontend type-checks each file against `api/types.ts` and renders the main screens with it ([ADR 0009](adr/0009-api-contract-samples.md)). |
| End-to-end (Playwright) | 35 tests in 8 spec files | The whole stack in a browser through nginx: sign-in and access, the ticket lifecycle, teams, notifications, SLA timers and settings, and live updates between two browsers. |
| Accessibility (axe) | 12 of the end-to-end tests, about 39 scans a run | Every main screen, dialog and error state against WCAG 2.1 A and AA, in light and dark mode and at phone width, with no rules switched off. |

CI (GitHub Actions) runs four jobs on every push to `main` and every pull request:

1. **Backend**: build, the full test suite, and a NuGet vulnerability check.
2. **Frontend**: lint, the contract type-check and unit tests, the production build, and an audit of production dependencies.
3. **Docker**: builds and starts the production compose file on its own, then checks that the API is healthy through nginx, the security headers are present, nginx hides its version, the demo admin can't sign in, and only the web port is published.
4. **End-to-end**: starts the development stack (with demo data) and runs the Playwright suite, uploading the report.

Dependabot keeps NuGet, npm, GitHub Actions, Dockerfile and Compose image dependencies current, grouping each ecosystem's updates into one pull request.

## Deployment

`docker-compose.yml` is the production configuration and is safe to run as it is: the API runs in Production, the database password is required, no demo accounts are created, and only the web container publishes a port (`WEB_PORT`, default 8080). An admin can be seeded from `Seed__Admin__*` settings. Each container has a health check, and the API waits for a healthy database and nginx for a healthy API.

`compose.override.yml` is picked up automatically by `docker compose up` on a developer's machine. It switches the API to Development, seeds the demo accounts and sample tickets, and publishes the database and API on `127.0.0.1` only.

| Endpoint | Purpose |
| --- | --- |
| `/health/live` | The process is up; checks no dependencies. For restart decisions. |
| `/health/ready` and `/health` | The API can reach PostgreSQL: 200 "Healthy" or 503 "Unhealthy". For load balancers and the compose health checks. |
| `/api/status` | Name, version and server time, anonymously; the environment name only in Development. |

Every setting, its default and the hardening checklist are in [`DEPLOYMENT.md`](DEPLOYMENT.md).
