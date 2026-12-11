# ResolveDesk

Support ticket system built with .NET 11, ASP.NET Core (Blazor and Minimal APIs), EF Core, PostgreSQL and Redis.

## Quick start

Prerequisite: Docker with Docker Compose. No .NET SDK is needed on your machine - everything runs in containers.

```bash
cp .env.example .env   # set HOST_UID/HOST_GID to `id -u` / `id -g` if they are not 1000
docker compose up
```

Open <http://localhost:8080>. Blazor rebuilds and restarts the app when you edit a file.

On startup the app applies pending migrations and seeds the roles plus the first Admin from `ADMIN_EMAIL`, `ADMIN_PASSWORD` and `ADMIN_DISPLAY_NAME` in `.env`.

## Commands

| What | Command |
|---|---|
| Run the app | `docker compose up` |
| Run tests | `docker compose --profile test run --rm tests` |
| One-off .NET command | `docker compose run --rm web dotnet <command>` |
| Shell in the web container | `docker compose run --rm web bash` |
| Stop | `docker compose down` |

`docker compose down -v` also deletes the database and Redis volumes - ask before using it.

## Migrations

The app migrates on startup. The EF Core CLI is a local tool (`dotnet-tools.json`), never installed globally, for creating migrations or updating the database by hand:

```bash
docker compose run --rm web dotnet tool restore
docker compose run --rm web dotnet ef migrations add <Name> \
  --project src/ResolveDesk.Infrastructure --startup-project src/ResolveDesk.Infrastructure \
  --output-dir Persistence/Migrations
docker compose run --rm web dotnet ef database update \
  --project src/ResolveDesk.Infrastructure --startup-project src/ResolveDesk.Infrastructure
```

## Layout

```
src/ResolveDesk.Domain          entities, status rules, SLA calculation (no dependencies)
src/ResolveDesk.Application     use cases, authorization checks, interfaces
src/ResolveDesk.Infrastructure  EF Core, Identity, Redis, migrations
src/ResolveDesk.Web             Blazor UI, API endpoints, background jobs
tests/ResolveDesk.UnitTests
tests/ResolveDesk.IntegrationTests
docs/                          features, architecture and database design
```

## Why the containers run as your user

Compose starts containers with `HOST_UID:HOST_GID` from `.env`. Otherwise files created in the bind-mounted project directory (`bin/`, `obj/`, the NuGet cache) would be owned by root and hard to delete or edit.

The NuGet cache lives in `artifacts/nuget` (ignored by git) so restores survive container restarts.
