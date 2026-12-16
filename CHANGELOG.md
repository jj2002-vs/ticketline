# Changelog

All notable changes to Ticketline are recorded here. Versions follow [Semantic Versioning](https://semver.org).

## [0.1.0] - 2026-12-16

### Added

- ASP.NET Core 10 API with `/api/status` and a `/health` check that tests the PostgreSQL connection
- EF Core with the Npgsql provider, ready for the first tables in M1
- React + TypeScript frontend showing live API and database status
- Docker Compose setup for the database, API and frontend (nginx forwards API calls)
- Integration tests with xUnit, WebApplicationFactory and Testcontainers
- GitHub Actions CI for backend tests, frontend lint/build and Docker image builds
- Dependabot for NuGet, npm, Docker and GitHub Actions updates
