# ResolveDesk

ResolveDesk is a support ticket system built with .NET 11, ASP.NET Core, Blazor, EF Core, PostgreSQL, and Redis. Customers create tickets; agents claim and work on them; admins manage agents, categories, and assignments. Every ticket has one owner, one status, SLA deadlines, and an append-only history.

## Quick start

Prerequisite: Docker with Docker Compose. No .NET SDK or database needs to be installed on the host.

```bash
cp .env.example .env
# Set HOST_UID and HOST_GID to the output of `id -u` and `id -g` if they are not 1000.
docker compose up
```

Open <http://localhost:8080>. In development, `dotnet watch` rebuilds and restarts the app when files change.

On startup the app applies migrations and seeds roles and the first admin from `ADMIN_EMAIL`, `ADMIN_PASSWORD`, and `ADMIN_DISPLAY_NAME`. With the example values, sign in as:

| User | Password |
|---|---|
| `admin@resolvedesk.local` | `Admin123!` |

Change these values in `.env` before sharing an instance.

### Development demo data

The development Compose service sets `Demo__Seed=true`, so a fresh development database also gets demo customers, agents, tickets, comments, and SLA breaches. The seed code checks both this option and the Development environment, so demo data is not created in Production.

| Demo user | Role | Password |
|---|---|---|
| `alice.customer@example.com` | Customer | `Demo123!` |
| `bob.customer@example.com` | Customer | `Demo123!` |
| `agent@example.com` | Agent | `Demo123!` |
| `agent2@example.com` | Agent | `Demo123!` |

## Useful URLs

| URL | Purpose |
|---|---|
| `/` | Blazor application |
| `/tickets` | Ticket lists |
| `/dashboard` | Staff dashboard (Agent/Admin) |
| `/scalar` | Interactive API reference (Development only) |
| `/openapi/v1.json` | OpenAPI document (Development only) |
| `/health/live` | Process liveness |
| `/health/ready` | Readiness |

## Commands

| What | Command |
|---|---|
| Run the app | `docker compose up` |
| Run all tests | `docker compose --profile test run --rm tests` |
| Build only | `docker compose run --rm web dotnet build ResolveDesk.slnx` |
| One-off .NET command | `docker compose run --rm web dotnet <command>` |
| Shell in the web container | `docker compose run --rm web bash` |
| Stop | `docker compose down` |

`docker compose down -v` also deletes PostgreSQL and Redis volumes. Ask before using it.

## Tests

```bash
docker compose --profile test run --rm tests
```

- **Unit tests** cover pure Domain rules: ticket validation, status workflow, and SLA deadline/pause calculations.
- **Integration tests** run the real application against real PostgreSQL and Redis. They cover authentication, permissions, ticket workflow, comments, internal-note privacy, SLA jobs, dashboard counts, Redis caching, demo seeding, error responses, and OpenAPI availability.

Compose gives tests their own PostgreSQL and Redis services (`db-test`/`redis-test`), separate from the development data services. Integration test classes still share that test database, so xUnit parallelization is disabled for deterministic aggregate assertions.

GitHub Actions runs the solution tests against service containers on pushes and pull requests, builds the production Docker image, and smoke-tests it.

## Migrations

The app migrates on startup. The EF Core CLI is a local tool from `dotnet-tools.json`, never a global install:

```bash
docker compose run --rm web dotnet tool restore
docker compose run --rm web dotnet ef migrations add <Name> \
  --project src/ResolveDesk.Infrastructure --startup-project src/ResolveDesk.Infrastructure \
  --output-dir Persistence/Migrations
docker compose run --rm web dotnet ef database update \
  --project src/ResolveDesk.Infrastructure --startup-project src/ResolveDesk.Infrastructure
```

## Production image

The root `Dockerfile` is a multi-stage build: SDK image for restore/publish, then the ASP.NET Core runtime image running as the built-in non-root `app` user.

```bash
docker build -t resolvedesk .
```

Run it on a Docker network where the PostgreSQL and Redis hostnames resolve:

```bash
docker run --rm \
  --publish 8080:8080 \
  --network <network-with-db-and-redis> \
  --env ConnectionStrings__Default='Host=db;Port=5432;Database=resolvedesk;Username=resolvedesk;Password=<password>' \
  --env ConnectionStrings__Redis='redis:6379' \
  --env Jwt__SigningKey='<set-from-your-secret-store>' \
  --env Admin__Email='<admin-email>' \
  --env Admin__Password='<admin-password>' \
  resolvedesk
```

Supply real values through your deployment secret store and use a strong JWT signing key. Terminate HTTPS at your reverse proxy. The interactive Scalar/OpenAPI endpoints are not published outside Development.

## API

API routes use the `/api/v1` prefix and JWT bearer tokens. The Blazor UI uses Identity cookies. Page components and endpoints call the same Application use cases rather than calling the API over HTTP.

Common endpoints:

| Endpoint | Access |
|---|---|
| `POST /api/v1/auth/register` | Anyone |
| `POST /api/v1/auth/token` | Anyone |
| `GET, POST /api/v1/tickets` | Signed in; creation is Customer-only |
| `GET /api/v1/tickets/{id}` | Owning customer, Agent, or Admin |
| `GET, POST /api/v1/tickets/{id}/comments` | Owning customer, Agent, or Admin |
| `POST /api/v1/tickets/{id}/claim` | Agent/Admin |
| `PUT /api/v1/tickets/{id}/assignee` | Admin |
| `POST /api/v1/tickets/{id}/status` | Per workflow rules |
| `PUT /api/v1/tickets/{id}/priority` | Assignee or Admin |
| `GET /api/v1/tickets/{id}/events` | Agent/Admin |
| `GET, POST, PUT /api/v1/categories` | Read signed in; writes Admin |
| `GET by id, POST, PUT /api/v1/users` | Admin |
| `GET /api/v1/dashboard/summary` | Agent/Admin |

Errors are returned as `application/problem+json` (`ProblemDetails`) for validation failures, unauthorized/forbidden requests, not-found tickets, workflow conflicts, optimistic-concurrency conflicts, rate-limit rejections, and unexpected API errors. In Development, visit `/scalar` to try authenticated requests interactively.

## Architecture

ResolveDesk is a layered modular monolith: one deployable application, separated so business rules can be tested without HTTP, Blazor, EF Core, or Identity.

```text
ResolveDesk.Web                 Blazor UI, Minimal API endpoints, background service
        |
        v
ResolveDesk.Application         use cases, authorization checks, interfaces/DTOs
        |
        v
ResolveDesk.Domain              tickets, workflow, priorities, SLA deadline rules

ResolveDesk.Infrastructure      EF Core/PostgreSQL, Identity, Redis, JWT, migrations
        -> Application + Domain
```

References point inward. `Web` composes `Infrastructure` at startup, while Blazor pages and API endpoints share Application services. There is intentionally no generic repository, MediatR, or AutoMapper layer: each Application interface represents a real use case.

Important runtime patterns:

- Blazor interactive server components use `IDbContextFactory`; each operation gets and disposes its own `DbContext`.
- Ticket updates use PostgreSQL `xmin` optimistic concurrency. The loser receives a conflict and reloads instead of silently overwriting the winner.
- A `BackgroundService` runs every minute (configurable) to flag SLA breaches once and auto-close tickets resolved for 72 hours. Runs are idempotent, so repeated or overlapping execution is safe.
- Dashboard summaries are cached with HybridCache: memory locally and Redis as the shared secondary cache for 30 seconds. PostgreSQL remains authoritative, and a cache failure falls back to a direct query.
- SLA clocks include paused time. Waiting-on-customer and resolved time are accumulated in `paused_seconds`, and priority changes recalculate deadlines from creation time plus paused time.
- Ticket history is append-only. Status, assignee, priority, claim, and SLA breach changes are recorded as events; system events have no actor.

## Design decisions

### Layered modular monolith

**Problem:** business rules embedded in pages and endpoints get duplicated and become hard to test. **Decision:** keep Domain and Application separate from UI and infrastructure. **Trade-off:** more files and mapping. This fits ResolveDesk because workflow, ownership, comments, and SLA rules are valuable enough to test independently.

### Blazor interactive server without a JavaScript framework

**Problem:** the app needs usable screens without adopting a separate frontend stack. **Decision:** use Blazor Web App with interactive server rendering. **Trade-off:** each signed-in user holds a live server connection, so services must not keep long-lived DbContexts.

### PostgreSQL xmin optimistic concurrency

**Problem:** two agents can claim or edit the same ticket at once. **Decision:** updates check the row version read by the caller. **Trade-off:** the losing request must reload. Conflicts are rare here, while silent overwrite would be worse.

### PostgreSQL source of truth, Redis for transient data

**Problem:** dashboard counts are read often, while cookie-protection keys must survive restarts. **Decision:** use HybridCache with Redis for 30-second dashboard summaries and store Data Protection keys in Redis. **Trade-off:** dashboard numbers can be up to 30 seconds stale. The dashboard remains available if caching fails.

### Repeat-safe background jobs

**Problem:** SLA deadlines and reopen windows expire while nobody is watching. **Decision:** a one-minute background service flags each breach once, closes expired resolutions, and tolerates concurrent updates. **Trade-off:** detection can be up to one interval late. A scheduler with distributed locking would be preferable if the app were scaled to many instances.

### Real-database integration tests

**Problem:** in-memory database substitutes can behave differently from PostgreSQL. **Decision:** run integration tests against real PostgreSQL and Redis in dedicated test services. **Trade-off:** slower, serialized tests. The benefit is that EF translations, permissions, indexes, migrations, and cache behavior are verified against the actual stack without touching development data.

## Layout

```text
src/ResolveDesk.Domain          entities, status rules, SLA calculation
src/ResolveDesk.Application     use cases, authorization checks, interfaces
src/ResolveDesk.Infrastructure  EF Core, Identity, Redis, migrations, JWT
src/ResolveDesk.Web             Blazor UI, API endpoints, background jobs
tests/ResolveDesk.UnitTests
tests/ResolveDesk.IntegrationTests
docs/                           features, architecture, and database design
```

## Configuration and security notes

- Real secrets belong only in the ignored `.env` file or your deployment secret store. `.env.example` contains development examples only.
- Self-registration always creates a Customer. Only an Admin creates Agents.
- Customers receive “not found” for another customer’s ticket and never see internal notes or ticket history.
- Auth endpoints are rate-limited and Identity lockout is enabled.
- Development containers run as `HOST_UID:HOST_GID` so bind-mounted files are not owned by root. The production image instead uses its built-in non-root `app` user.
- The NuGet cache lives in ignored `artifacts/nuget`, so restores survive container recreation.

## Out of scope for version 1

Email notifications, file attachments, business-hour calendars, multiple organisations, and chat. See `docs/FEATURES.md` for the full business specification.
