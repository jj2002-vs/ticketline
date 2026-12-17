# 0009: API contract samples shared by backend and frontend tests

- **Status:** Accepted
- **Date:** 2026-12-17

## Context

The frontend's TypeScript types in `frontend/src/api/types.ts` are written by hand to match the API's JSON. Frontend unit tests mock the API with fixtures built from those same types, so they confirm the frontend agrees with itself, not with the backend. During milestone 2, the escalations endpoint returned flat fields (`ticketId`, `clock`) while the notifications bell read a nested `ticket` object and `clockKind`. Every unit test passed, and opening the bell crashed the app. It was found by chance, while taking screenshots for the README.

## Decision

Keep real API responses in `contracts/` at the repository root, one JSON file per shape the frontend reads (16 files: tickets and ticket detail for agents and staff, comments, teams, escalations, SLA policies, calendars, holidays, the current user per role, agents, categories, and a validation problem). Both test suites check against them.

- **Backend** (`ContractSampleTests`): replays a short, scripted working morning on a scratch database with a stopped test clock. Tickets are raised, worked, replied to, set Pending, breached by the real sweep and acknowledged. It compares every response's structure (property names, nesting and kinds of value) with the committed file, and fails with a path-by-path diff when they drift. User IDs, row versions and trace IDs are normalised so the files are stable. Running with `UPDATE_CONTRACTS=1` rewrites the files after an intended change.
- **Frontend** (`src/test/contracts.test.tsx`, type-checked by `tsconfig.contracts.json` as part of `npm test`): each sample must be assignable to its TypeScript type, enum values must be ones the frontend knows, and the main screens (queue, detail for agents and staff, bell, admin pages) render from the samples without crashing.

## Consequences

- A renamed, moved or retyped field fails the tests on whichever side changed: the backend test if the API drifts from the samples, and the frontend type-check if the types drift.
- An intended API change is a visible, reviewable diff in `contracts/`, followed by the frontend type changes it needs.
- The samples cover shapes, not every value or every endpoint. Behaviour is still tested by each side's own tests, and new response shapes have to be added deliberately.
- The frontend's Docker build only sees `frontend/`, so the contract test is checked by its own tsconfig rather than the app's.

## Alternatives considered

- **Generating the TypeScript client from the OpenAPI document** (NSwag, openapi-typescript). Removes hand-written types, but adds a generation step and tooling. It also trusts the OpenAPI document, which describes the C# types but not, for example, which fields are null for staff.
- **Consumer-driven contracts with Pact.** Built for independent teams and services. Heavy for one repository with one client.
- **A shared schema (JSON Schema or zod) validated at run time.** Catches drift in production rather than in CI, and adds a run-time dependency to the frontend.
