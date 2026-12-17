# 0001: Minimal APIs organised by feature, not MVC controllers

- **Status:** Accepted
- **Date:** 2026-12-16

## Context

The API is a JSON backend for one single-page app. It has a modest number of endpoints per feature (tickets, comments, teams, SLA settings, escalations), each with its own authorisation rule and validation. ASP.NET Core offers two ways to build it: MVC controllers with attributes, filters and model binding conventions, or minimal APIs, where routes are mapped to handler delegates in code.

We wanted every response an endpoint can produce to be obvious from its code, authorisation to be visible at the route, and as little framework convention as possible between a request and the handler that serves it.

## Decision

Use minimal APIs, grouped by feature folder. Each feature exposes a `Map…Endpoints` extension method on `IEndpointRouteBuilder` that creates a route group (`/api/tickets`, `/api/teams`, …), applies `RequireAuthorization` per route where it differs from the default, and maps handlers that are plain static methods.

- Handlers take their dependencies (DbContext, `TimeProvider`, `ClaimsPrincipal`, services) as parameters.
- They return `TypedResults` with an explicit `Results<…>` union, so the possible outcomes appear in the signature and in the OpenAPI document.
- Validation is explicit: handlers collect field errors and return a `ValidationProblem` through small shared helpers (`Problems.Field`, `TextRules`), instead of relying on data annotations.
- Errors are RFC 9457 problem details everywhere, including requests the framework can't bind (a dedicated exception handler turns them into 400s in every environment).

## Consequences

- Reading one file shows a feature's routes, who can call them, and every status code each one returns.
- No hidden behaviour from filters or conventions. The cost is that cross-cutting concerns are written as ordinary code: the shared validation helpers, the security middleware, the fallback authorisation policy.
- Handlers are easy to test through the HTTP surface with `WebApplicationFactory`, which is how almost all backend tests work.
- Large handlers need deliberate extraction (for example the ticket list's query parsing) because there is no controller class to hang helpers on.

## Alternatives considered

- **MVC controllers.** Familiar and well tooled, but attribute routing, filters and automatic model validation spread an endpoint's behaviour across several places, and `ActionResult` hides the set of possible responses.
- **Libraries on top of minimal APIs (Carter, FastEndpoints).** They add structure, but also a dependency and their own conventions, for a project whose size doesn't need them.
