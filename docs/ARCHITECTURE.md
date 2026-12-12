# ResolveDesk: Architecture

## 1. Stack
.NET 11, C# 15, ASP.NET Core (Minimal APIs), Blazor Web App (interactive server), EF Core 11 with Npgsql, PostgreSQL 19, Redis 8, ASP.NET Core Identity, xUnit, Docker Compose.

## 2. Layout
```
src/ResolveDesk.Domain          entities, status rules, SLA calculation (no dependencies)
src/ResolveDesk.Application     use cases, authorization checks, interfaces
src/ResolveDesk.Infrastructure  EF Core, Identity, Redis, migrations
src/ResolveDesk.Web             Blazor UI, API endpoints, background jobs
tests/ResolveDesk.UnitTests
tests/ResolveDesk.IntegrationTests
```
References point inward: Web -> Application -> Domain; Infrastructure -> Application, Domain. Web wires up Infrastructure at startup.

Blazor pages and API endpoints call the same Application use cases, so a rule is written once. Blazor does not call its own API over HTTP.

## 3. Decisions

### Layered modular monolith
- **Problem:** business rules mixed into pages and endpoints get duplicated and are hard to test.
- **Solution:** one deployable app split into the four projects above.
- **New problem:** more files and mapping; layers can become empty ceremony.
- **Use / avoid:** use when rules are worth testing alone; avoid for a tiny CRUD tool.
- **Decide:** if a class only forwards a call, remove it. No generic repository, no MediatR, no AutoMapper.

### Blazor interactive server
- **Problem:** the app needs usable screens without a JavaScript framework.
- **Solution:** UI written in C#, running on the server.
- **New problem:** each user holds a live connection; long-lived DbContext instances cause errors.
- **Use / avoid:** good for internal tools; poor for offline or very large public sites.
- **Decide:** use IDbContextFactory, one context per operation. Login and register pages use static server rendering because they set cookies.

### Optimistic concurrency (PostgreSQL xmin)
- **Problem:** two agents claim the same ticket and one silently overwrites the other.
- **Solution:** each update checks the row version that was read.
- **New problem:** the losing user must handle a conflict.
- **Use / avoid:** good when conflicts are rare; use row locks when they are constant.
- **Decide:** never retry a claim automatically; return HTTP 409 and show a reload message.

### Redis
- **Problem:** dashboard counts are recalculated often, and login keys are lost when a container is recreated.
- **Solution:** (1) HybridCache with Redis for dashboard summaries, 30 s expiry; (2) Data Protection keys stored in Redis, with append-only persistence on a volume.
- **New problem:** slightly stale counts and one more service to run.
- **Use / avoid:** cache read-heavy data that may be stale; never cache permission checks or ticket edits.
- **Decide:** PostgreSQL is the source of truth. The dashboard must still work if the cache fails.

### Background service for SLA jobs
- **Problem:** deadlines pass while nobody is looking.
- **Solution:** a BackgroundService runs every minute: flags breaches, auto-closes resolved tickets.
- **New problem:** with several app instances the job runs several times.
- **Use / avoid:** fine for one instance; use a job scheduler with locking when scaling out.
- **Decide:** make each run safe to repeat. Use TimeProvider so tests control the clock.

### Separate test database
- **Problem:** in-memory fakes behave differently from PostgreSQL.
- **Solution:** integration tests run against a real database in a Compose test profile.
- **New problem:** slower tests and state to clean between them.
- **Use / avoid:** integration tests for queries and permissions; unit tests for pure rules.
- **Decide:** do not mount the Docker socket into containers (it gives control of the host).

## 4. API (prefix /api/v1, JSON)
| Method and path | Who |
|---|---|
| POST /auth/register, POST /auth/token | Anyone |
| GET, POST /tickets | Signed in (customers see own); POST is Customer only |
| GET /tickets/{id} | Owner, Agent, Admin |
| GET, POST /tickets/{id}/comments | Owner, Agent, Admin |
| GET /tickets/{id}/events | Agent, Admin |
| POST /tickets/{id}/claim | Agent, Admin |
| PUT /tickets/{id}/assignee | Admin |
| POST /tickets/{id}/status | Per workflow table |
| PUT /tickets/{id}/priority | Assignee, Admin |
| GET /categories, GET /categories/{id} | Signed in |
| POST /users, GET/PUT /users/{id} | Admin |
| GET /dashboard/summary | Agent, Admin |
| GET /health/live, /health/ready (no prefix) | Anyone |

- API uses JWT bearer tokens; the UI uses cookies.
- Errors use ProblemDetails: 400 validation, 401, 403, 404, 409 conflict or invalid transition, 429.
- Ticket mutations are loaded and validated on the server, then saved with the PostgreSQL `xmin` concurrency check; a conflict returns 409 and the client should reload.
- Rate limit the auth endpoints and enable Identity lockout.
- OpenAPI document with a Scalar reference page in Development.

## 5. Containers
| Service | Image | Note |
|---|---|---|
| web | mcr.microsoft.com/dotnet/sdk:11.0 (dev) | dotnet watch, port 8080 |
| db | postgres:19 | volume mounted at /var/lib/postgresql |
| redis | redis:8 | appendonly yes |
| tests | sdk:11.0 | Compose profile "test" |

Production image: multi-stage Dockerfile, built with sdk:11.0, run on aspnet:11.0 as a non-root user.
