# ResolveDesk: Database

## Conventions
snake_case names, Guid v7 primary keys (Guid.CreateVersion7), `timestamptz` in UTC, enums stored as smallint, changes only through EF Core migrations.

## Tables

### users (ASP.NET Core Identity, Guid key)
Identity columns plus: display_name varchar(100), is_active bool, created_at. Roles use the Identity role tables.

### categories
id, name varchar(60) unique, is_active bool, created_at

### sla_policies
priority smallint PK, first_response_minutes int > 0, resolution_minutes int > 0

### tickets
| Column | Type | Null | Note |
|---|---|---|---|
| id | uuid | no | PK |
| number | bigint | no | unique, sequence starting at 1001 |
| title | varchar(150) | no | |
| description | varchar(5000) | no | |
| category_id | uuid | no | FK categories |
| customer_id | uuid | no | FK users |
| assignee_id | uuid | yes | FK users |
| priority | smallint | no | |
| status | smallint | no | |
| created_at, updated_at | timestamptz | no | |
| first_response_due_at, resolution_due_at | timestamptz | no | |
| first_responded_at, paused_at, resolved_at, closed_at | timestamptz | yes | paused_at set while waiting, resolved, or closed |
| paused_seconds | bigint | no | default 0 |
| response_breached_at, resolution_breached_at | timestamptz | yes | set once |

Concurrency token: PostgreSQL system column `xmin`.
Check: status New has no assignee; Assigned, InProgress, WaitingOnCustomer and Resolved have one.

### ticket_comments
id, ticket_id FK, author_id FK, body varchar(5000), is_internal bool, created_at

### ticket_events (append only)
id, ticket_id FK, actor_id FK null (null = system), type smallint, old_value, new_value, created_at

## Indexes
| Index | Serves |
|---|---|
| tickets (customer_id, created_at desc) | a customer's list |
| tickets (assignee_id, status) | an agent's queue |
| tickets (status, priority, created_at) | filtered lists |
| tickets (resolution_due_at) where resolution_breached_at is null | SLA job |
| ticket_comments (ticket_id, created_at) | conversation |
| ticket_events (ticket_id, created_at) | history |

Text search starts with ILIKE. Consider full-text search only after measuring a slow query.

All foreign keys use restrict on delete.

## Seed data
Roles, the four SLA policies, a few categories, and one Admin from environment variables. Seeding is safe to run twice.

## Redis keys
| Key | Content | Expiry |
|---|---|---|
| resolvedesk:dashboard:* | cached summaries | 30 s |
| resolvedesk:dataprotection-keys | cookie encryption keys | none |
