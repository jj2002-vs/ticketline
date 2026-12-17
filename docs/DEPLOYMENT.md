# Deploying Ticketline

Ticketline runs as three containers: PostgreSQL (`db`), the ASP.NET Core API (`api`) and nginx serving the React app (`web`). Only `web` is reachable from outside; it serves the app and forwards `/api` and `/health` to the API.

There are two Compose files:

| File | Used by | What it sets |
| --- | --- | --- |
| `docker-compose.yml` | Production: `docker compose -f docker-compose.yml …` | Production mode, migrations on startup, no demo data, only the web port published, restart policies, health checks |
| `compose.override.yml` | Local development: plain `docker compose …` loads it automatically | Development mode with demo accounts and sample tickets, plus the database (`127.0.0.1:5432`) and API (`127.0.0.1:5080`) on your machine only |

## Running in production

1. **Create `.env`** next to `docker-compose.yml` (it's git-ignored):

   ```bash
   cp .env.example .env
   ```

   Set `POSTGRES_PASSWORD` to a long random value, e.g. from `openssl rand -base64 32`. Compose refuses to start without it.

2. **Optionally create the first admin.** Fill in `Seed__Admin__Email`, `Seed__Admin__Password` and `Seed__Admin__DisplayName`. The API creates that account on startup if it doesn't exist yet, and blank values skip this step. After the first start, remove the password from `.env`.

3. **Start it:**

   ```bash
   docker compose -f docker-compose.yml up -d --build --wait
   ```

   `--wait` returns once all three containers pass their health checks. The API applies any pending database migrations as it starts.

4. **Check it:** `curl http://localhost:8080/health` should print `Healthy`.

The `-f docker-compose.yml` matters. Without it, Compose also loads `compose.override.yml`, and you'd get Development mode with public demo accounts.

### Put HTTPS in front

The web container speaks plain HTTP on port 8080. In production, put a TLS-terminating reverse proxy in front of it: Caddy, Traefik, nginx on the host, or a cloud load balancer.

- If the proxy runs on the same machine, set `WEB_PORT=127.0.0.1:8080` in `.env` so only the proxy can connect.
- The proxy should send `X-Forwarded-Proto: https`. The web container passes it on, so the API knows the browser used HTTPS. That lets it mark the session cookie `Secure`, and makes nginx add `Strict-Transport-Security`.
- Redirect HTTP to HTTPS at the proxy.

A minimal Caddy example, which also gets the certificate:

```
helpdesk.example.com {
    reverse_proxy 127.0.0.1:8080
}
```

## What's hardened

- **Nothing but the web container is exposed.** The database and API have no published ports in production, so other containers on the same Compose network are the only things that can reach them.
- **No demo data in production.** Demo accounts and sample tickets are only seeded in Development (the override file). CI checks this on every run: the production stack must refuse the demo admin's password.
- **Security headers** on every response from nginx:
  - `Content-Security-Policy`: scripts, styles, fonts and API calls may only come from this site, and no other site may frame it. The app is built entirely into external files, so no inline code needs to be allowed.
  - `X-Frame-Options: DENY`: the same no-framing rule, for older browsers (protects against clickjacking).
  - `X-Content-Type-Options: nosniff`: browsers must trust the declared content type, not guess one.
  - `Referrer-Policy: strict-origin-when-cross-origin`: other sites see only the domain, never full ticket URLs.
  - `Permissions-Policy`: no camera, microphone or location access.
  - `Cross-Origin-Opener-Policy: same-origin`: isolates the app's window from pages that open it.
  - `Strict-Transport-Security`: sent only when the request came in over HTTPS through your proxy.
  - The nginx version is hidden, and request bodies are capped at 1 MB.
- **Caching:** hashed build files under `/assets/` are cached for a year, `index.html` is always revalidated so a new release shows up immediately, and API responses keep their own headers.
- **Changes only from Ticketline's own pages.** Besides the SameSite=Strict session cookie, the API refuses (403) any request that changes data when the browser reports it came from another origin, which includes other sub-domains of your domain (`Sec-Fetch-Site`).
- **One outbound request a week.** The API's only call out of your network is the weekly download of UK bank holidays from `www.gov.uk` (HTTPS, 10-second timeout, response capped at 1 MB). If your firewall blocks it, the API logs a warning and keeps the holidays it already has, starting with the ones bundled with it (2021 to 2029). Set `Holidays__Enabled=false` to skip the download altogether, or point `Holidays__FeedUrl` at a mirror to keep them current.
- **Self-healing:** every service has a health check and `restart: unless-stopped`. The API waits for a healthy database, and nginx waits for a healthy API. nginx re-resolves the API's address, so a restarted API container is picked up.

## Backups

All data lives in the `db-data` volume. Take regular logical backups:

```bash
docker compose -f docker-compose.yml exec -T db pg_dump -U ticketline -d ticketline --format=custom > ticketline-$(date +%F).dump
```

Restore into a running stack:

```bash
docker compose -f docker-compose.yml exec -T db pg_restore -U ticketline -d ticketline --clean --if-exists < ticketline-2026-12-16.dump
```

Store backups somewhere other than the server, and test a restore occasionally.

## Upgrading

```bash
git pull
docker compose -f docker-compose.yml up -d --build --wait
```

The API applies new migrations when it starts, so back up first. Dependabot proposes patch and minor updates to packages, base images and CI actions every week. Major versions (.NET, Node, PostgreSQL) are left as deliberate decisions.

A new PostgreSQL **major** version can't read the old data files directly: `pg_dump` with the old version, switch the image tag, then `pg_restore` into the new, empty volume.

## Local development

```bash
cp .env.example .env          # once; the default dev password is fine locally
docker compose up -d --build  # loads compose.override.yml too
```

This runs in Development mode with migrations, the demo accounts and sample tickets. The database and API are also available on `127.0.0.1:5432` and `127.0.0.1:5080` for local tools, and nowhere else. The app is at <http://localhost:8080>.

## CI

Every push and pull request runs four jobs:

- **Backend:** build, tests against a real PostgreSQL, and a check that fails on NuGet packages with known vulnerabilities.
- **Frontend:** lint, tests and build. It fails on high or critical npm advisories in production dependencies, and only reports advisories in dev tooling.
- **Docker:** starts the production configuration and checks it's healthy, sends the security headers, hides the nginx version, rejects the demo password, and doesn't expose the database or API ports.
- **End-to-end:** starts the development stack and runs the Playwright browser tests.

The workflow only has read access to the repository. Superseded runs on a pull request are cancelled, and every job has a time limit.

Actions are pinned to major version tags (e.g. `actions/checkout@v7`) rather than commit SHAs. Tags are easier to read and Dependabot keeps them current. Pinning full SHAs would protect against a compromised tag, at the cost of noisier updates, and is worth switching to if this ever handles real customer data.

## Settings reference

Set these in `.env` (Compose passes the ones it knows about) or as environment variables. Double underscores stand for nesting (`Seed__Admin__Email` is `Seed:Admin:Email`).

| Setting | Default | What it does |
| --- | --- | --- |
| `POSTGRES_PASSWORD` | none (required) | Database password used by both the database and the API |
| `WEB_PORT` | `8080` | Where nginx is published; `127.0.0.1:8080` keeps it local behind your TLS proxy |
| `Database__MigrateOnStartup` | `true` in Compose | Applies pending database migrations when the API starts |
| `Seed__Admin__Email`, `Seed__Admin__Password`, `Seed__Admin__DisplayName` | blank (skipped) | Creates the first admin if missing; never changes an existing password |
| `RateLimits__Login__PerIpPermitLimit` | `10` | Sign-in attempts per client IP per window |
| `RateLimits__Login__PerEmailPermitLimit` | `5` | Sign-in attempts per email per window |
| `RateLimits__Login__WindowSeconds` | `60` | Rate-limit window |
| `ForwardedHeaders__KnownNetworks__0`, `__1`, … | loopback and private ranges | Proxies trusted to send `X-Forwarded-For` / `X-Forwarded-Proto` |
| `Tickets__AutoAssign` | `true` | Hands each new ticket to the member of its team who has waited longest for one (round-robin). `false` leaves new tickets unassigned in the team's queue |
| `Tickets__AutoClose__Enabled` | `true` | Closes Resolved tickets 7 days after they were resolved (checked hourly) |
| `Sla__Sweep__Enabled` | `true` | Runs the SLA sweep, which records at-risk and breached targets, adds the breach note, notifies the team lead and raises the priority |
| `Sla__Sweep__IntervalSeconds` | `60` | How often the sweep runs. Values below 1 use the default. Safe on several API instances at once |
| `Holidays__Enabled` | `true` | Refreshes UK bank holidays from GOV.UK. With `false`, only the snapshot bundled with the app (2021 to 2029) is used; it's loaded at startup either way |
| `Holidays__FeedUrl` | `https://www.gov.uk/bank-holidays.json` | Where the bank holidays are downloaded from (for example an internal mirror) |
| `Holidays__RefreshInterval` | `7.00:00:00` (7 days) | Time between refreshes, as `days.hours:minutes:seconds`. Anything under a minute uses the default |
| `Holidays__StartupDelay` | `00:01:00` | Wait after startup before the first refresh, so the app finishes starting first |

The session cookie is marked Secure outside Development, so production must be served over HTTPS (see above).
