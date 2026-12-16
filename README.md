# Ticketline

![CI](https://github.com/jj2002-vs/ticketline/actions/workflows/ci.yml/badge.svg)

An IT helpdesk and ticketing system. Staff raise tickets, IT agents work them against response-time targets (SLAs), and admins set the rules.

> **Status: M0, foundations.** The API, database and frontend run together locally and in CI. Ticketing features start in M1. See the [roadmap](#roadmap).

## Tech stack

| Layer | Choice |
| --- | --- |
| API | C# · ASP.NET Core 10 (minimal APIs) |
| Data | PostgreSQL 17 · Entity Framework Core (Npgsql provider) |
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

| Endpoint | What it does |
| --- | --- |
| `GET /api/status` | API name, version and environment |
| `GET /health` | `Healthy` (200) when the database is reachable, `Unhealthy` (503) when not |
| `GET /openapi/v1.json` | OpenAPI document (Development only) |

## Tests

```bash
dotnet test
```

The database health test starts a throwaway PostgreSQL container with Testcontainers, so Docker needs to be running. The frontend is checked with `npm run lint` and `npm run build`. CI runs all of this on every push and pull request.

## Project structure

```text
.
├── backend/
│   ├── src/Ticketline.Api/          ASP.NET Core API
│   │   ├── Data/                    EF Core DbContext
│   │   └── Health/                  Database health check
│   ├── tests/Ticketline.Api.Tests/  xUnit integration tests
│   └── Dockerfile
├── frontend/                        React + TypeScript (Vite), served by nginx in Docker
├── .github/                         CI workflow and Dependabot config
├── docker-compose.yml
└── Ticketline.slnx
```

## Roadmap

- [x] **M0: Foundations.** Repo, Docker Compose, CI, health checks
- [ ] **M1: Core tickets.** Sign-in with roles, raise and work tickets, statuses, comments and internal notes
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
- **Development credentials only.** The passwords in `appsettings.Development.json` and `docker-compose.yml` exist only for local use. Deployed environments get theirs from environment variables.
