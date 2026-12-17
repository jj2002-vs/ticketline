# Ticketline

![CI](https://github.com/jj2002-vs/ticketline/actions/workflows/ci.yml/badge.svg)

An IT helpdesk and ticketing system. Staff raise tickets, IT agents work them against response-time targets (SLAs), and admins set the rules.

> **Status: M2 complete:** teams, round-robin assignment, business-hours SLA timers with UK bank holidays, and escalation. Email and live updates (M3) come next. See the [roadmap](#roadmap).

## Screenshots

![Agent view: the split-view queue sorted by priority, with SLA chips showing time left, one ticket at risk and two breached, and a P1 ticket open with its details and service targets](docs/screenshots/agent-queue.png)

| Service targets on a ticket | Notifications for a team lead |
| --- | --- |
| ![The Service targets panel: first response met at 09:38 and resolution on track, due Fri 18 Dec at 09:30, counted in working hours](docs/screenshots/sla-panel.png) | ![The notifications panel open, listing two missed first-response targets with the priority raise each one caused and an Acknowledge button](docs/screenshots/notifications.png) |
| **Staff view of a ticket** | **Raising a ticket** |
| ![A staff member viewing their P1 ticket, which says "We aim to fix this by Thu 17 Dec, 14:08", with the conversation below](docs/screenshots/staff-view.png) | ![The raise-a-ticket form with a title, description, category and plain-language urgency options](docs/screenshots/new-ticket.png) |
| **Admin settings: SLA targets** | **Admin settings: working hours** |
| ![The SLA targets page with first-response and resolution targets, business hours or 24/7, and the at-risk percentage for each priority](docs/screenshots/admin-sla-targets.png) | ![The working hours for the UK calendar, Monday to Friday 09:00 to 17:00, with its upcoming England and Wales bank holidays listed](docs/screenshots/admin-working-hours.png) |
| **Dark mode** | **On a phone** |
| ![The agent view in dark mode, with a ticket whose first response is at risk](docs/screenshots/dark-mode.png) | ![The agent queue and a staff member's ticket on phone-sized screens](docs/screenshots/phone.png) |

## Tech stack

| Layer | Choice |
| --- | --- |
| API | C# · ASP.NET Core 10 (minimal APIs) |
| Data | PostgreSQL 17 · Entity Framework Core (Npgsql provider) · EF migrations |
| Auth | ASP.NET Core Identity · HttpOnly cookie sessions · role-based policies |
| Frontend | React 19 · TypeScript · Vite · React Router · TanStack Query |
| Tests | xUnit · WebApplicationFactory · Testcontainers · Vitest · Testing Library |
| Infrastructure | Docker Compose · nginx · GitHub Actions · Dependabot |

## Architecture

```mermaid
flowchart LR
    browser[Browser] --> web["React app (nginx)"]
    web -- "/api, /health" --> api[ASP.NET Core API]
    api --> db[(PostgreSQL)]
```

The browser only ever talks to one origin. nginx (or the Vite dev server during development) forwards `/api` and `/health` to the API, so there's no CORS configuration to maintain.

## Documentation

- [Architecture](docs/architecture.md): the moving parts, request flows, code structure, security model and tests
- [Architecture decision records](docs/adr/README.md): why the main technical choices were made
- [How SLAs work](docs/sla.md): timers, business hours, bank holidays and escalation, with worked examples
- [Deployment](docs/DEPLOYMENT.md): running it for real, every setting and the hardening checklist

## Running it locally

You'll need the [.NET 10 SDK](https://dotnet.microsoft.com/download), [Node.js](https://nodejs.org) (LTS) and [Docker Desktop](https://www.docker.com/products/docker-desktop/).

### Option A: everything in Docker

```bash
cp .env.example .env        # Windows: copy .env.example .env
docker compose up --build
```

Open <http://localhost:8080> and sign in with one of the [demo accounts](#demo-accounts).

Plain `docker compose up` also loads `compose.override.yml`, which is the local development setup: Development mode, demo accounts, sample tickets, and the database and API on `127.0.0.1` for debugging. `docker-compose.yml` on its own is the production setup; see [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

### Option B: development mode (hot reload)

Run the database in Docker, and the API and frontend on your machine:

```bash
docker compose up db -d
dotnet run --project backend/src/Ticketline.Api
```

In a second terminal:

```bash
cd frontend
npm install
npm run dev
```

Open <http://localhost:5173>. The API listens on <http://localhost:5080>. Don't run Option A at the same time, because both use port 5080.

In Development the API applies database migrations and creates the demo accounts on startup.

### Demo accounts

These use the password `Demo#Password1` (local development only).

| Role | Email | Name | Can |
| --- | --- | --- | --- |
| Staff | `staff@ticketline.test` | Priya Shah, Finance | Raise tickets and see their own |
| Agent | `agent@ticketline.test` | Tom Reid, IT Service Desk | Work everyone's tickets |
| Admin | `admin@ticketline.test` | Alex Morgan, IT Service Desk | Everything an agent can, plus manage users, teams, SLA targets and working hours |

Six more staff accounts (for example `mei.lin@ticketline.test` in Pharmacy) use the same password.

Tom is in the Service Desk and Desktop Support teams. Alex leads the Service Desk and is also in Infrastructure.

### Sample tickets

So the app never opens on an empty queue, Development also creates 13 sample tickets from the last ten days. They cover every status and priority, with replies and internal notes, and they're raised by staff across Finance, HR, Pharmacy, Estates, Operations and Reception. Each one is played through the same rules as the API (priority matrix, status workflow, staff replies reopening Pending tickets, team routing and SLA timers), so depending on when they're seeded some are at risk or already breached, and the SLA sweep escalates those as it would in production. The seeder only runs on a database with no tickets, so it never duplicates itself or touches real data. Turn it off with `Seed:SampleTickets: false`.

### Endpoints

| Endpoint | Who | What it does |
| --- | --- | --- |
| `GET /api/status` | Anyone | API name, version and environment |
| `GET /health/live` | Anyone | `Healthy` while the process is running (no dependencies checked) |
| `GET /health/ready` | Anyone | `Healthy` (200) when the database is reachable, `Unhealthy` (503) when not |
| `GET /health` | Anyone | Same as `/health/ready` |
| `POST /api/auth/login` | Anyone | Sign in with `{ "email", "password" }`; sets the session cookie |
| `POST /api/auth/logout` | Anyone | Ends the session |
| `GET /api/auth/me` | Signed in | The current user and their roles |
| `GET /api/users` | Admin | Every user with their roles |
| `GET /api/agents` | Agent, Admin | People tickets can be assigned to |
| `GET /api/categories` | Signed in | Ticket categories |
| `POST /api/tickets` | Signed in | Raise a ticket (agents can also set impact and raise for someone else) |
| `GET /api/tickets` | Signed in | List tickets. Staff only see their own. Filters: `status` and `priority` (names in any case; repeat them or separate with commas for several, e.g. `status=New&status=Open` or `status=New,Open`; an unknown name is a 400), `categoryId`, `teamId`, `assignee` (`me`, `unassigned` or an ID), `search` (title or `TL-1234`), `sla` (agents only: `atRisk`, `breached` or `dueToday`, among New, Open and Pending tickets), `sort` (`newest`, `oldest`, `priority`, `updated`, or `due` for agents only), `page`, `pageSize` |
| `GET /api/tickets/{id}` | Signed in | One ticket with its team and SLA timers (404 if staff ask for someone else's). Staff only get the resolution timer's state and due time |
| `PATCH /api/tickets/{id}` | Agent, Admin | Edit title, description, category, impact, urgency, team, device or location. Only an active team can be chosen; moving a ticket to another team unassigns it if the assignee isn't in that team |
| `POST /api/tickets/{id}/assign` | Agent, Admin | Assign or unassign; assigning a New ticket opens it |
| `POST /api/tickets/{id}/status` | Signed in | Change status, following the workflow below |
| `GET /api/tickets/{id}/comments` | Signed in | The ticket's conversation, oldest first. Staff never see internal notes |
| `POST /api/tickets/{id}/comments` | Signed in | Reply with `{ "body" }`; agents can add `"isInternal": true` for a note only support can see |
| `PATCH /api/tickets/{id}/comments/{commentId}` | Author | Edit your own comment |
| `DELETE /api/tickets/{id}/comments/{commentId}` | Author, Admin | Delete a comment (it stays in the thread as "deleted") |
| `GET /api/teams` | Agent, Admin | Every team with its working hours, lead, members and open-ticket count |
| `GET /api/teams/{id}` | Agent, Admin | One team |
| `POST /api/teams` | Admin | Add a team with `{ "name", "calendarId" }` |
| `PATCH /api/teams/{id}` | Admin | Rename, make inactive or active, or set the lead (`leadId`, or `clearLead: true`) |
| `PUT /api/teams/{id}/members/{userId}` | Admin | Add an agent or admin to the team, or add a former member back |
| `DELETE /api/teams/{id}/members/{userId}` | Admin | Remove someone from the team (refused while they're its lead) |
| `GET /api/events` | Signed in | Live updates as Server-Sent Events: small "this changed" hints, never ticket content. Staff receive only their own tickets' events, never internal notes or SLA changes; an escalation goes only to the lead it notifies. Up to 5 streams per person (429 beyond) |
| `GET /api/escalations` | Agent, Admin | Your notifications about missed and at-risk targets, newest first (up to 100); `unacknowledged=true` for the unread ones |
| `POST /api/escalations/{id}/acknowledge` | Agent, Admin | Mark a notification as read (the person notified, or an admin) |
| `GET /api/sla/policies` | Agent, Admin | The SLA targets for P1 to P5 |
| `PUT /api/sla/policies/{priority}` | Admin | Change one priority's targets (`Critical` or `P1`, and so on), sending all four fields; tickets raised afterwards use them. A business-hours target has to fit every calendar's working hours |
| `GET /api/calendars` | Agent, Admin | Working-hours calendars and how many teams use each |
| `POST /api/calendars` | Admin | Add working hours (a unique name, an IANA time zone, bank-holiday region, work days, opening and closing times), with room for the longest business-hours target |
| `PATCH /api/calendars/{id}` | Admin | Change working hours, keeping room for the longest business-hours target; timers already running keep their due times |
| `GET /api/calendars/{id}/holidays` | Agent, Admin | Bank holidays that calendar skips; `from` and `to` (default: the next 12 months; at most 3 years) |
| `GET /api/admin/mail/status` | Admin | Whether notification emails are on, the outbox counts by status, the oldest waiting email and the last failure (no addresses or credentials) |
| `GET /openapi/v1.json` | Anyone | OpenAPI document (Development only) |

### Ticket rules

**Priority** comes from impact × urgency, the standard IT service desk matrix. Staff choose urgency when they raise a ticket; impact starts Low until an agent assesses how many people are affected.

| Impact ↓ / Urgency → | High | Medium | Low |
| --- | --- | --- | --- |
| **High** | P1 Critical | P2 High | P3 Medium |
| **Medium** | P2 High | P3 Medium | P4 Low |
| **Low** | P3 Medium | P4 Low | P5 Planning |

**Statuses** run New → Open → Pending → Resolved → Closed.

```mermaid
stateDiagram-v2
    [*] --> New
    New --> Open
    New --> Pending
    Open --> Pending
    Pending --> Open
    New --> Resolved
    Open --> Resolved
    Pending --> Resolved
    Resolved --> Open: reopened
    Resolved --> Closed: confirmed, or after 7 days
    New --> Closed
    Open --> Closed
    Pending --> Closed
    Closed --> [*]
```

- Agents can make any of these moves. Resolving, or closing without resolving first, needs a note.
- Staff can reopen a Resolved ticket, confirm it (close it), or withdraw their own ticket at any point.
- A Resolved ticket closes by itself after 7 days; a background job checks hourly.
- Closed is final.
- A staff reply on a Pending ticket moves it back to Open, because that's what the agent was waiting for. Agent replies never change the status.
- Closed tickets take no new comments, and their existing comments can't be edited or deleted.
- New tickets are handed to an agent automatically (see below) but stay New until that agent clicks **Start work**, which moves the ticket to Open. Assigning a New ticket by hand, or taking it with **Assign to me**, opens it straight away.

### Teams and assignment

Every ticket belongs to a team, which works its own queue. Each category has a default team, and a new ticket goes to it:

| Team | Categories |
| --- | --- |
| Service Desk | Software, Accounts & access, Email, Other |
| Desktop Support | Hardware, Printing |
| Infrastructure | Network |

- **Round-robin assignment.** A new ticket goes to the team member who has waited longest for one (members who have never had one come first). Only active agents and admins in an active team take part. If nobody is available, the ticket waits unassigned in the team's queue. Turn this off with `Tickets:AutoAssign: false`.
- **Team views.** Agents see a view for each active team, with its open-ticket count, and each ticket shows its team. Agents can move a ticket to another team from its detail page.
- **Managing teams.** Admins add, rename and retire teams under **Admin settings → Teams**, choose each team's lead and members, and pick the working hours its SLA timers count. A retired (inactive) team keeps its queue, can't be chosen when moving a ticket, and nobody in it is handed new tickets automatically (new tickets in a category whose default team is retired still arrive in its queue, unassigned). Removing someone keeps them as a former member, so their history stays and they can be added back.
- **Leads** hear about the team's missed and at-risk targets (see SLAs). A team with no lead still gets the breach notes and priority raises, but nobody is notified.

### SLAs

Each ticket has two timers: **first response** (until an agent first replies to the requester) and **resolution** (until it's resolved). Their targets depend on the priority:

| Priority | First response | Resolution | At risk at |
| --- | --- | --- | --- |
| P1 Critical | 15 minutes | 4 hours | 75% |
| P2 High | 1 hour | 8 hours (1 working day) | 75% |
| P3 Medium | 4 hours | 24 hours (3 working days) | 75% |
| P4 Low | 8 hours (1 working day) | 40 hours (5 working days) | 75% |
| P5 Planning | 16 hours (2 working days) | 80 hours (10 working days) | 75% |

These are the seeded values. Admins can change them under **Admin settings → SLA targets**, including whether a priority counts business hours or runs 24/7. Changes apply to tickets raised afterwards; existing tickets keep their targets. A business-hours target has to fit into about two years of every calendar's working hours, so targets (or working hours) that could never fall due are refused when they're saved.

- **Business hours.** Timers count working time only, using the team's working hours. The seeded calendar is *UK – England & Wales*: Monday to Friday, 09:00 to 17:00, Europe/London time, skipping bank holidays. A ticket raised on Friday at 16:30 has used 30 minutes by the time the office closes, and its timers carry on at 09:00 on Monday.
- **UK bank holidays** come from the [GOV.UK bank holidays feed](https://www.gov.uk/bank-holidays.json). A snapshot for 2021 to 2029 ships with the app, and the API refreshes it weekly. Contains public sector information licensed under the Open Government Licence v3.0.
- **Pauses.** While a ticket is Pending (waiting for the requester) the resolution timer pauses. The first-response timer keeps running.
- **Meeting a target.** The first public reply from an agent or admin meets first response; internal notes, staff replies and Ticketline's own notes don't count. Resolving the ticket meets resolution (and stops first response if nobody had replied).
- **Reopening** a Resolved ticket resumes its timers, keeping the time already used.
- **Closing** stops both timers where they are.
- **Changing the priority** swaps in the current targets for the new priority and keeps the time already used, so a ticket can become due (or overdue) straight away. Moving it to another team recalculates the due times with that team's working hours.
- **At risk.** When a timer has used its policy's share of the target (75% by default), agents see an "At risk" chip and the team lead gets a notification.
- **Breached.** When a target is missed, Ticketline adds an internal note, notifies the team lead, and raises the ticket's priority one level (urgency first, or impact if urgency is already High; never above P1). Each timer gets at most one at-risk notification and one breach escalation, even if the ticket is reopened. Resolved and Closed tickets aren't escalated.
- **Notifications.** Agents and admins have a bell in the header listing their unread notifications, checked every minute and whenever you come back to the tab.
- **What staff see.** Staff never see timers or breaches. Their own tickets show a plain "We aim to fix this by Thu 17 Dec, 14:00", "Paused while we wait for your reply" when it's Pending, "Fixed" once it's resolved, and "We're still working on this" if the date has passed.
- **Upgrading.** Tickets raised before SLAs existed get their timers the first time the API starts with this version, worked out from their current priority and history. A Pending ticket counts as paused from its last update, and closed tickets get none.

More detail, with worked examples, is in [docs/sla.md](docs/sla.md).

### Database migrations

The schema lives in `backend/src/Ticketline.Api/Data/Migrations`. To change it, edit the model and add a migration:

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project backend/src/Ticketline.Api --output-dir Data/Migrations
```

### Frontend

The web app is a React 19 single-page app built with Vite. React Router handles pages and TanStack Query handles fetching and caching API data. Styles are plain CSS with design tokens (`src/styles/app.css`) and follow your system's light or dark setting.

| Screen | What it does |
| --- | --- |
| Sign-in | Email and password. In development it also lists the demo accounts, which fill the form when you click them |
| Ticket queue | A split view: queue views on the left (agents: All open, Assigned to me, Unassigned, At risk, Breached, Pending, Resolved, Closed, plus one view per team; staff: their own open, resolved and closed tickets), the ticket list in the middle with search and sorting (agents can also sort by Due soonest, and each row shows an SLA chip), and the selected ticket on the right |
| Ticket detail | Status, priority, team and details, the actions your role allows (start work, assign, change impact, urgency or team, resolve, reopen, withdraw), a Service targets panel for agents (or the "We aim to fix this by …" line for staff) and the conversation, with internal notes for agents |
| New ticket | Title, description, category, urgency, affected device and location; agents can also set impact |
| Notifications | A bell in the header for agents and admins: missed and at-risk targets with links to the tickets and an Acknowledge button for each |
| Live updates | Everything refreshes by itself when someone else changes something: the queue and its counts, the open ticket, its conversation and the bell. A "Live" marker in the header shows the connection (or "Reconnecting…"), and the open ticket says "Updated by …" when someone else changes it. Anything you're typing is kept |
| Admin settings | Admins only: Teams (members, lead, working hours), SLA targets for P1 to P5, and Working hours with upcoming bank holidays |

The view, search and sort live in the URL (`/tickets/1042?view=mine&q=vpn`), so links and the back button work as you'd expect. On narrow screens the list and the ticket take turns, with a link back to the list.

## Tests

```bash
dotnet test

cd frontend
npm test
```

Backend tests that need a database start a throwaway PostgreSQL container with Testcontainers, so Docker needs to be running. To use an existing PostgreSQL instead, set `TICKETLINE_TEST_DATABASE` to its connection string.

Frontend tests use Vitest and Testing Library. They render real screens in jsdom with the API mocked, and interact with them the way a person would (by labels, roles and button names). The frontend is also checked with `npm run lint` and `npm run build`. CI runs all of this on every push and pull request.

`contracts/` holds real API responses, one JSON file per shape the frontend reads. A backend test replays a short working morning on a fresh database and checks that every response still has the same fields, nesting and kinds of value. The frontend's `npm test` then type-checks each file against `src/api/types.ts` and renders the main screens with it, so a renamed or moved field fails a test on whichever side changed. After an intended API change, regenerate the files with `UPDATE_CONTRACTS=1 dotnet test`, then update the frontend types until `npm test` passes.

### End-to-end

`e2e/` holds a small [Playwright](https://playwright.dev) suite that drives the real app in a browser, through nginx, the API and PostgreSQL. It covers:

- signing in as each role, a rejected password, and signing out
- a ticket's whole life: staff raise it, an agent finds it by search, starts work on it, adds an internal note, replies and resolves it, and staff then see the reply (but never the internal note) and reopen it
- staff getting "Ticket not found" for a ticket somebody else raised
- an admin adding a team, an agent and a lead; the agent working the team's view and moving a ticket into it; the team being retired and leaving the agents' views
- the notifications bell for agents and admins (opening, closing with Escape) and its absence for staff
- SLA timers end to end: staff see when IT aim to fix their ticket (with no breach wording), agents see the queue chip, sort by Due soonest and read both targets, a public reply meets first response (an internal note doesn't), and Pending pauses the resolution for both sides
- live updates between two people at once: a ticket staff raise appears in the agent's queue, and the agent's reply appears on the requester's open ticket, without reloading
- admin settings: changing a priority's at-risk share (and putting it back), the UK calendar's upcoming bank holidays, and agents being kept out
- accessibility: [axe](https://github.com/dequelabs/axe-core) checks every main screen, its dialogs and error states against WCAG 2.1 A and AA, in light and dark mode and at phone width, and any violation fails the build

Each run creates its own uniquely named tickets and teams, so the tests don't depend on what's already in the database. CI starts the stack with Docker Compose and runs them on every push and pull request, and the HTML report is saved as a build artifact. To run them locally:

```bash
docker compose up -d --build
cd e2e
npm ci
npx playwright install chromium
npx playwright test
```

Set `E2E_BASE_URL` to test another address (e.g. `http://localhost:5173` for the Vite dev server), or `E2E_CHROME_PATH` to use an installed Chrome instead of Playwright's Chromium.

## Project structure

```text
.
├── backend/
│   ├── src/Ticketline.Api/          ASP.NET Core API
│   │   ├── Auth/                    Sign-in endpoints, roles and policies
│   │   ├── Data/                    DbContext, migrations, demo data
│   │   ├── Health/                  Liveness and readiness checks
│   │   ├── Live/                    Live-update events, the in-process bus and the /api/events stream
│   │   ├── Mail/                    Notification emails: templates, the outbox and SMTP sender, inbound parsing
│   │   ├── Sla/                     SLA timers and rules, business time, bank holidays, the sweep, escalations, settings
│   │   ├── Teams/                   Teams, members and round-robin assignment
│   │   ├── Tickets/                 Tickets, priority matrix, status workflow, auto-close job
│   │   └── Users/                   User model, admin and agent lists
│   ├── tests/Ticketline.Api.Tests/  xUnit integration tests
│   └── Dockerfile
├── frontend/                        React + TypeScript (Vite), served by nginx in Docker
│   └── src/
│       ├── api/                     API client, endpoint list and response types
│       ├── auth/                    Session state, sign-in and route guard
│       ├── components/              Priority, status and avatar badges; formatting helpers
│       ├── features/tickets/        Queue list, ticket detail and conversation, new-ticket form
│       ├── features/sla/            SLA chips, the Service targets panel and the staff due line
│       ├── features/escalations/    The notifications bell
│       ├── features/teams/          Admin: teams
│       ├── features/settings/       Admin: settings layout, SLA targets and working hours
│       ├── layout/                  App shell: header, search, queue views
│       ├── live/                    The live-updates stream, cache refreshes and the Live marker
│       ├── pages/                   Sign-in and the split-view tickets page
│       ├── styles/                  Design tokens and base styles
│       └── test/                    Test setup, fixtures, API mock, render helper and contract tests
├── contracts/                       Real API responses both sides test against (see Tests)
├── e2e/                             Playwright end-to-end tests
├── .github/                         CI workflow and Dependabot config
├── docker-compose.yml
└── Ticketline.slnx
```

## Roadmap

- [x] **M0: Foundations.** Repo, Docker Compose, CI, health checks
- [x] **M1: Core tickets**
  - [x] Sign-in with Staff, Agent and Admin roles
  - [x] Tickets API: impact × urgency priority, categories, device, assignment, New → Open → Pending → Resolved → Closed
  - [x] Comments and internal notes
  - [x] Frontend screens: sign-in, split-view queue, ticket detail with conversation, new-ticket form
- [x] **M2: SLAs and queues**
  - [x] Teams with leads, category routing and round-robin auto-assignment
  - [x] First-response and resolution timers per priority, in business hours (with UK bank holidays) or 24/7
  - [x] At-risk and breach escalation: notes, notifications and priority raises
  - [x] Admin settings for teams, SLA targets and working hours
- [ ] **M3: Email and live updates.** Email-to-ticket, threaded replies, notifications, live agent view
- [ ] **M4: Knowledge base.** Articles, full-text search, suggested fixes while raising a ticket
- [ ] **M5: Reporting and audit.** Dashboard, SLA compliance, append-only audit log, CSV export
- [ ] **M6: Ship it.** Hosted demo with a sign-in for each role

## Design notes

- **Live updates are hints, not data.** The server streams "ticket 1013 changed" over Server-Sent Events after each change commits, and the browser refetches through the normal endpoints, so authorisation stays in one place and nothing leaks through the stream. See [architecture](docs/architecture.md#live-updates).
- **Integration tests use a real PostgreSQL**, not an in-memory fake. Behaviour like constraints, transactions and SQL translation only shows up against the real database.
- **The connection string is read when a DbContext is created**, not at startup, so tests, Docker and CI can each supply their own through configuration.
- **Separate liveness and readiness checks.** `/health/live` only says the process is up, so a database blip doesn't get the API restarted; `/health/ready` checks the database and is what Docker, nginx and the frontend use.
- **Production-safe by default.** `docker-compose.yml` runs in Production with a required database password, no demo accounts and only the web port published; development conveniences live in `compose.override.yml`. CI starts the production stack and checks that the demo password is refused and the database and API ports are closed.
- **Defence in depth for sign-in.** Sign-in is rate-limited per client IP and per email (429 with Retry-After), lockout responses take as long as any other failure, and the session cookie is Secure outside Development. The client IP and scheme are only taken from `X-Forwarded-*` headers sent by trusted proxy networks.
- **Sessions survive restarts.** ASP.NET Core's data-protection keys are stored in PostgreSQL, so redeploying or running several API instances doesn't sign everyone out.
- **Security headers from nginx.** A strict Content-Security-Policy (no inline scripts), `X-Frame-Options: DENY`, `nosniff`, a referrer policy and HSTS when served over HTTPS. The Inter font is self-hosted, so no third-party requests.
- **Every endpoint's access is pinned by a test.** An authorization matrix test lists every route and who may call it; adding an endpoint without deciding its access fails the build.
- **Images come from the AWS public mirror of Docker's official images** (`public.ecr.aws/docker/library/...`). Docker Hub rate-limits anonymous pulls, and shared CI runners hit that limit often. .NET images come from Microsoft's own registry.
- **Cookie sessions, not tokens in JavaScript.** The session cookie is HttpOnly (scripts can't read it) and SameSite=Strict (other sites can't make the browser send it), which is the safer pattern for a browser app served from the same origin as its API. SameSite treats every sub-domain of your domain as the same site, so the API also refuses any request that changes data when the browser's `Sec-Fetch-Site` header says it came from another origin.
- **Secure by default.** A fallback authorization policy means every endpoint needs a signed-in user unless it explicitly opts out.
- **Sign-in doesn't leak which emails exist.** An unknown email, a wrong password and a locked account all get the same response, and unknown emails still run a password hash so response times match. Five failed attempts lock an account for five minutes.
- **Rules live in small, plain classes.** The priority matrix, status workflow, business-time maths and SLA timer rules are pure functions with their own unit tests, separate from the HTTP and database code.
- **Working hours are built in local time.** Each working day's 09:00–17:00 window is worked out in the calendar's time zone and only then converted to UTC, so the clocks changing in March and October never shift the office hours. Everything stored is UTC.
- **Bank holidays work offline.** A bundled snapshot means a fresh install (or one with no internet access) has the right holidays from the first start; the weekly GOV.UK refresh only ever adds or corrects, and a failed download changes nothing.
- **Indexed for open work, not history.** A trigram index serves title search, a `(created_at, id)` index serves newest/oldest lists, and a partial index on unmet SLA timers serves "Due soonest". At 20,000 tickets every request answers within 15 ms at the 95th percentile; see [Performance](docs/sla.md#performance).
- **The SLA sweep is safe to run twice.** Several API instances can sweep at once: each escalation is unique per ticket, timer and kind, a breach is handled in one transaction that locks the ticket row first, and the breach time is stamped at the due time rather than when it was noticed.
- **Round-robin without races.** Picking the next agent locks the team's member rows in a fixed order, so tickets raised at the same moment queue up for a few milliseconds instead of going to the same person.
- **No silent overwrites.** Every change sends the ticket version it was based on. If someone else saved in between (PostgreSQL's `xmin` changed), the API answers 409 Conflict instead of overwriting their edit.
- **Deleting a comment keeps its place in the thread.** The text is removed but the row stays, so the conversation still reads in order and replies make sense.
- **Comments don't touch the ticket row**, so adding one never changes the ticket's version or causes an edit conflict. Only a staff reply that reopens a Pending ticket updates the ticket, in the same transaction as the comment.
- **Staff get 404, not 403, for other people's tickets**, so ticket numbers can't be probed to see which exist.
- **Ticket numbers start at 1001** (`TL-1001`), from a PostgreSQL identity column.
- **A split view for the queue.** Agents keep their place in the list while they read and work a ticket, as in an email inbox. Which view, search and sort they're on is kept in the URL rather than in component state.
- **The API enforces the rules and the UI mirrors them.** The frontend only offers the actions your role and the ticket's status allow, but every rule is still checked on the server, so a crafted request gets the same answer as the hidden button would.
- **Frontend performance: the screen's own data first.** The sign-in check is preloaded from `index.html`, so it runs while the scripts download instead of after them. The nav's queue counts start just after the first render and at low priority, because browsers send only six requests at a time to one server over HTTP/1.1 and the list or ticket on screen shouldn't wait behind a dozen counts. The admin screens are a separate download, fetched early when an admin points at or tabs to *Admin settings*. Libraries sit in their own long-cached file, so a release that only changes the app costs about 20 KB gzipped to fetch again. Data stays fresh for 15 seconds, so returning to the tab doesn't refetch every list and count at once (the notifications bell still checks). Measured on a cold load with Chrome's Fast 3G profile and 4× CPU slowdown, the agent queue's largest paint went from about 4.2 s to 3.1 s and a ticket's from 4.3 s to 3.1 s; first-load JavaScript is 128 KB gzipped.
- **One place for API calls.** Every request goes through `src/api/endpoints.ts`, which turns problem-details errors into a typed `ApiError`. A 401 from any request signs the person out of the UI, which then sends them to the sign-in page.
- **Roles are seeded by migration**, so every environment has them; demo users are only created where configured.
- **Development credentials only.** The passwords in `appsettings.Development.json` and `docker-compose.yml` exist only for local use. Deployed environments get theirs from environment variables.
