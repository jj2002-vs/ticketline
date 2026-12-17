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
- Don't buffer `/api/events`, the live-updates stream (Server-Sent Events), and allow it to stay open: it's one long response per open tab, with a heartbeat every 20 seconds. The web container's nginx already passes it through unbuffered with a one-hour read timeout; Caddy streams it as is, while other proxies may need buffering turned off and a read timeout over a minute for that path. The API also sends `X-Accel-Buffering: no`. Live updates come from one API instance's memory, so run a single API container (several would need a shared event backplane).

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
| `Live__HeartbeatSeconds` | `20` | Seconds between heartbeat comments on the live-updates stream, so proxies keep idle streams open |
| `Live__MaxConnectionsPerUser` | `5` | Live-update streams one person may have open at once (one per tab); more get a 429 |
| `Live__BufferSize` | `256` | Events held for a connection that isn't keeping up; beyond that the oldest are dropped and the browser is told to refetch everything |

The session cookie is marked Secure outside Development, so production must be served over HTTPS (see above).

### Email

Ticketline sends notification emails through an SMTP relay. Mail is off by default and nothing below is needed until you switch it on. Once `Mail__Enabled` is `true`, the API refuses to start unless the sender, the domain, the SMTP host, the reply-token key and the public address are set. With Docker Compose, use the `MAIL_*` and `APP_PUBLIC_BASE_URL` variables in `.env` (see `.env.example`).

Who gets which email:

| Email | Sent to | When |
| --- | --- | --- |
| Ticket received | The requester | A ticket is raised for them by someone else (people who raise their own ticket on the web aren't told what they just did) |
| Agent replied | The requester | An agent or admin posts a public reply; internal notes never email anyone |
| Waiting for you | The requester | An agent moves the ticket to Pending |
| Resolved | The requester | An agent resolves the ticket, with the resolution note |
| Assigned to you | The agent | They're given a ticket, by round-robin or by someone else (not when they take it themselves) |
| Requester replied | The assignee, or the team lead while nobody has the ticket | The requester replies |
| SLA at risk / SLA breached | The team lead | The SLA sweep records an escalation; these are sent straight away and never merged |

Nobody is emailed about a change they made, nothing goes out about a Closed ticket, and the system user and switched-off accounts are never emailed. Every email about a ticket shares one thread (`In-Reply-To`/`References`), has `[TL-1234]` in its subject, and replies go to the ticket's own address (`support+tl1234.<token>@<Mail__Domain>`). The token is an HMAC of the ticket number with `Mail__ReplyTokenKey`, so it can't be guessed. The admin **Email** page (Admin settings → Email) shows whether mail is on, the outbox counts and the last failure.

| Setting | Default | What it does |
| --- | --- | --- |
| `Mail__Enabled` | `false` | Master switch. While `false`, nothing is queued or sent |
| `Mail__From` | none | The From address, e.g. `Ticketline <support@example.com>` |
| `Mail__Domain` | none | Domain used in Message-IDs and reply addresses, normally the From address's domain |
| `Mail__ReplyTokenKey` | none | Secret (at least 32 characters) that signs each ticket's reply address. Keep it stable: changing it breaks replies to emails already sent |
| `App__PublicBaseUrl` | none | The address people open Ticketline at, e.g. `https://helpdesk.example.com`, used for links in emails |
| `Mail__Smtp__Host` | none | The SMTP relay to send through |
| `Mail__Smtp__Port` | `587` | Its port |
| `Mail__Smtp__Security` | `StartTls` | `StartTls` (upgrade a plain connection, usually port 587), `SslOnConnect` (TLS from the start, usually 465) or `None` (only for a relay on a private network) |
| `Mail__Smtp__Username`, `Mail__Smtp__Password` | blank | Sign-in for the relay; leave both blank if it doesn't need one. Set the password through `.env` or the environment, never in a committed file |
| `Mail__Smtp__TimeoutSeconds` | `30` | How long one SMTP command may take before the try counts as failed |
| `Mail__Outbox__SenderEnabled` | `true` | Whether this instance runs the background sender. Several instances can all send safely; this lets you keep sending to one |
| `Mail__Outbox__PollSeconds` | `5` | How often the sender looks for emails that are due |
| `Mail__Outbox__MaxAttempts` | `6` | Tries before an email is marked Failed. Waits between tries double from 1 minute, up to 6 hours. A permanent refusal (a 5xx reply, such as an unknown recipient) fails at once |
| `Mail__Outbox__CoalesceSeconds` | `120` | Emails to the same person about the same ticket queued within this many seconds of each other go out as one, so each waits this long first. `0` sends straight away and never merges |

How sending works:
- Emails are written to the `outbound_emails` table in the same transaction as the change they're about, so an email goes out exactly when its change is saved.
- The sender claims due rows with `FOR UPDATE SKIP LOCKED`, so several API instances never send the same email.
- A claim lasts 2 minutes. If a sender stops mid-send, the email is picked up again after that, with the same Message-ID, so mail apps treat a rare duplicate as the same message.
- Every email is marked `Auto-Submitted: auto-generated`, so out-of-office replies don't come back.
- In development, `docker compose up` also starts GreenMail, a local test mail server that catches every email. Read a mailbox through its API, e.g. `http://localhost:8025/api/user/staff@ticketline.test/messages/INBOX`. Nothing leaves your machine.
- Logs carry outbox and ticket IDs only, never addresses, subjects or bodies. Stored errors have email addresses removed.

