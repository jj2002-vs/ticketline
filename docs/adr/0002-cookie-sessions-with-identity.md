# 0002: Cookie sessions with ASP.NET Core Identity, not JWTs

- **Status:** Accepted
- **Date:** 2026-12-16

## Context

Ticketline has three roles (Staff, Agent, Admin) and one client: its own React app, served from the same origin as the API by nginx. Sign-in is by email and password, with demo accounts in development. The common alternative for SPAs is a JWT kept in browser storage and sent as a bearer token, which any script running on the page can read.

## Decision

Use ASP.NET Core Identity for users, password hashing, roles and lockout, with its encrypted cookie as the session:

- The cookie (`ticketline.auth`) is HttpOnly, SameSite=Strict, Secure outside Development, with an 8-hour sliding expiry. The API answers 401 or 403 instead of redirecting to a login page.
- A fallback authorisation policy requires a signed-in user on every endpoint unless it explicitly allows anonymous access. Routes add `AgentOrAdmin` or `Admin` policies where needed.
- Data-protection keys, which encrypt the cookie, are stored in PostgreSQL so sessions survive restarts and work across instances.
- Sign-in is rate-limited per client IP and per email, and Identity locks an account after five failures.
- Because SameSite=Strict still sends the cookie with requests from sibling sub-domains, any state-changing request whose `Sec-Fetch-Site` header says it came from another origin is refused (added after the milestone-2 security review).

## Consequences

- A cross-site scripting bug can't steal the session: scripts can't read the cookie.
- No token refresh logic, storage or expiry handling in the frontend; signing out is a server call that clears the cookie.
- Cross-site request forgery has to be handled explicitly. SameSite=Strict, JSON-only endpoints (form posts get 415) and the `Sec-Fetch-Site` check cover it.
- The API is shaped for its own browser client. Third-party or mobile clients would need another scheme (for example bearer tokens or an external identity provider) added alongside.

## Alternatives considered

- **JWT bearer tokens in browser storage.** Stateless and client-agnostic, but readable by any script on the page, and revocation and refresh add complexity a same-origin app doesn't need.
- **An external identity provider (Entra ID, Keycloak) with OpenID Connect.** The right choice for an organisation's real helpdesk, but it makes a self-contained demo much harder to run. It remains an option for a later milestone.
