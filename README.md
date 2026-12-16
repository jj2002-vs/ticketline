# Ticketline

![CI](https://github.com/jj2002-vs/ticketline/actions/workflows/ci.yml/badge.svg)

An IT helpdesk and ticketing system. Staff raise tickets, IT agents work them against response-time targets (SLAs), and admins set the rules.

> **Status: M1 in progress.** Sign-in with roles is done; tickets come next. See the [roadmap](#roadmap).

## Tech stack

| Layer | Choice |
| --- | --- |
| API | C# · ASP.NET Core 10 (minimal APIs) |
| Data | PostgreSQL 17 · Entity Framework Core (Npgsql provider) · EF migrations |
| Auth | ASP.NET Core Identity · HttpOnly cookie sessions · role-based policies |
| Frontend | React · TypeScript · Vite |
| Tests | xUnit · WebApplicationFactory · Testcontainers |
| Infrastructure | Docker Compose · nginx · GitHub Actions · Dependabot |

## Architecture

```mermaid
flowchart LR
    browser[Browser] --> web["React app (nginx)"]
    web -- "/api, /health" --> api[ASP.NET Core API]
    api --> db[(PostgreSQL)]
```

The browser only ever talks to one origin. nginx (or the Vite dev server during development) forwards `/api` and `/health` to the API, so there's no CORS configuration to maintain.

## Running it locally

You'll need the [.NET 10 SDK](https://dotnet.microsoft.com/download), [Node.js](https://nodejs.org) (LTS) and [Docker Desktop](https://www.docker.com/products/docker-desktop/).

### Option A: everything in Docker

```bash
docker compose up --build
```

Open <http://localhost:8080>. Both status cards should turn green.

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

All three use the password `Demo#Password1` (local development only).

| Role | Email | Name | Can |
| --- | --- | --- | --- |
| Staff | `staff@ticketline.test` | Priya Shah, Finance | Raise tickets and see their own |
| Agent | `agent@ticketline.test` | Tom Reid, IT Service Desk | Work everyone's tickets |
| Admin | `admin@ticketline.test` | Alex Morgan, IT Service Desk | Everything an agent can, plus manage users |

### Endpoints

| Endpoint | Who | What it does |
| --- | --- | --- |
| `GET /api/status` | Anyone | API name, version and environment |
| `GET /health` | Anyone | `Healthy` (200) when the database is reachable, `Unhealthy` (503) when not |
| `POST /api/auth/login` | Anyone | Sign in with `{ "email", "password" }`; sets the session cookie |
| `POST /api/auth/logout` | Anyone | Ends the session |
| `GET /api/auth/me` | Signed in | The current user and their roles |
| `GET /api/users` | Admin | Every user with their roles |
| `GET /openapi/v1.json` | Anyone | OpenAPI document (Development only) |

### Database migrations

The schema lives in `backend/src/Ticketline.Api/Data/Migrations`. To change it, edit the model and add a migration:

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project backend/src/Ticketline.Api --output-dir Data/Migrations
```

## Tests

```bash
dotnet test
```

Tests that need a database start a throwaway PostgreSQL container with Testcontainers, so Docker needs to be running. To use an existing PostgreSQL instead, set `TICKETLINE_TEST_DATABASE` to its connection string. The frontend is checked with `npm run lint` and `npm run build`. CI runs all of this on every push and pull request.

## Project structure

```text
.
├── backend/
│   ├── src/Ticketline.Api/          ASP.NET Core API
│   │   ├── Auth/                    Sign-in endpoints, roles and policies
│   │   ├── Data/                    DbContext, migrations, demo data
│   │   ├── Health/                  Database health check
│   │   └── Users/                   User model and admin endpoints
│   ├── tests/Ticketline.Api.Tests/  xUnit integration tests
│   └── Dockerfile
├── frontend/                        React + TypeScript (Vite), served by nginx in Docker
├── .github/                         CI workflow and Dependabot config
├── docker-compose.yml
└── Ticketline.slnx
```

## Roadmap

- [x] **M0: Foundations.** Repo, Docker Compose, CI, health checks
- [ ] **M1: Core tickets**
  - [x] Sign-in with Staff, Agent and Admin roles
  - [ ] Tickets API: impact × urgency priority, categories, device, assignment, New → Open → Pending → Resolved → Closed
  - [ ] Comments and internal notes
  - [ ] Frontend screens
- [ ] **M2: SLAs and queues.** Teams, auto-assignment, business-hours SLA timers, escalation
- [ ] **M3: Email and live updates.** Email-to-ticket, threaded replies, notifications, live agent view
- [ ] **M4: Knowledge base.** Articles, full-text search, suggested fixes while raising a ticket
- [ ] **M5: Reporting and audit.** Dashboard, SLA compliance, append-only audit log, CSV export
- [ ] **M6: Ship it.** Hosted demo with a sign-in for each role

## Design notes

- **Integration tests use a real PostgreSQL**, not an in-memory fake. Behaviour like constraints, transactions and SQL translation only shows up against the real database.
- **The connection string is read when a DbContext is created**, not at startup, so tests, Docker and CI can each supply their own through configuration.
- **A health endpoint from day one.** Docker, hosting platforms and the frontend all use `/health` to tell whether the API can actually reach its database.
- **Images come from the AWS public mirror of Docker's official images** (`public.ecr.aws/docker/library/...`). Docker Hub rate-limits anonymous pulls, and shared CI runners hit that limit often. .NET images come from Microsoft's own registry.
- **Cookie sessions, not tokens in JavaScript.** The session cookie is HttpOnly (scripts can't read it) and SameSite=Strict (other sites can't make the browser send it), which is the safer pattern for a browser app served from the same origin as its API.
- **Secure by default.** A fallback authorization policy means every endpoint needs a signed-in user unless it explicitly opts out.
- **Sign-in doesn't leak which emails exist.** An unknown email, a wrong password and a locked account all get the same response, and unknown emails still run a password hash so response times match. Five failed attempts lock an account for five minutes.
- **Roles are seeded by migration**, so every environment has them; demo users are only created where configured.
- **Development credentials only.** The passwords in `appsettings.Development.json` and `docker-compose.yml` exist only for local use. Deployed environments get theirs from environment variables.
