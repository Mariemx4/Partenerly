# PostgreSQL and local data

Docker Compose creates a PostgreSQL 16 database named `partnerly`. The application uses Npgsql and EF Core. Database identifiers and Identity tables in `schema.sql` match the runnable code.

## Where data comes from

| File | Purpose |
| --- | --- |
| `schema.sql` | Idempotent PostgreSQL SQL regenerated from the EF migrations with `dotnet ef migrations script --idempotent` (see below). Use it for inspection or controlled manual application. EF migrations remain the only source of truth. |
| `seed/catalog.json` | Development only: five fictional workspaces, each with an owner account, `admin@partnerly.example` as platform admin, three campaign briefs, a negotiated collaboration, its conversation and a future meeting. |
| `../src/Partnerly.Infrastructure/SampleCatalog.cs` | Creates Identity accounts through UserManager, workspaces, owner memberships and the platform-admin grant, then the business fixtures, using stable IDs. Idempotent per item. |
| `../src/Partnerly.Infrastructure/Migrations/` | Authoritative schema changes and EF model snapshot. |

The application applies migrations before loading fixtures. Seeding runs only in Development with `Seed:Enabled=true`, under a transaction-scoped advisory lock. Existing users, workspaces, memberships and admin grants are kept; business fixtures load once (checked by the first stable campaign ID). The seed transaction succeeds or rolls back as a unit. Restarting the app preserves user edits. Dates are relative to first initialization, so deadlines and meetings are useful on first launch.

The catalog uses illustrative businesses, reserved email domains, negotiated fees in TND and professional portfolio photography. The people and businesses are fictional. Photographs describe the work and do not identify account holders.

## Schema at a glance

| Tables | Relationship |
| --- | --- |
| `AspNetUsers` (+ Identity tables) | Accounts, password hashes, email confirmation, lockout and security stamps. |
| `Workspaces` | A brand, creator or agency with its public profile fields. Former `Profiles` rows kept their ids. |
| `Memberships` | User ↔ workspace with one role and a status (`invited`/`active`/`revoked`). One live membership per pair (partial unique index). |
| `Roles`, `Permissions`, `RolePermissions` | Predefined roles per workspace type and their permission codes, seeded by migration in every environment. |
| `Invitations` | Email-bound team invitations: SHA-256 token hash only, 7-day expiry, single use. |
| `PlatformAdmins` | Platform admin/moderator grants, separate from workspace roles. |
| `AuditEntries` | Append-only audit trail; a trigger rejects UPDATE, DELETE and TRUNCATE. |
| `Campaigns`, `Proposals` | A workspace publishes briefs. Another workspace may send one proposal per brief. `Proposals.Revision` is the concurrency token. |
| `OfferVersions` | Append-only scope and fee history. |
| `Messages`, `Notifications` | Messages belong to the partnership. Each notification targets one workspace. |
| `Meetings`, `Reviews` | Meetings appear for both partners. Each side may leave one review per completed partnership. |
| `Grants` | Workspace-to-workspace publishing access (team / agency), interim until agency mandates (V3). |

Amounts use `numeric(12,3)` with a `character(3)` currency (TND). All timestamps are UTC. Campaign deadlines are calendar dates.

## Change the model

From the solution root, install the project-pinned EF command and regenerate both the migration and the SQL snapshot after every model change. `database/schema.sql` is always produced by the last command below; never edit it by hand and never run the planned-model SQL in `docs/architecture/02-database/` against the application database.

```powershell
dotnet tool restore
dotnet ef migrations add YourChange --project src/Partnerly.Infrastructure --startup-project src/Partnerly.Web
dotnet ef migrations script --idempotent --project src/Partnerly.Infrastructure --startup-project src/Partnerly.Web --output database/schema.sql
```

For a fresh installation with empty discovery, start Compose with `PARTNERLY_SEED_ENABLED=false` in a local `.env` file. In the Visual Studio profile use the environment variable `Seed__Enabled=false`. Disabling fixture loading preserves existing records. To experiment with a separate fresh database, choose a new Compose project and stop the original stack to release the host ports.

## Photographs

These four downloaded Unsplash photographs ship under `src/Partnerly.Web/wwwroot/images/` and render offline. Each URL identifies the specific image used.

- Camera portfolio cover — https://images.unsplash.com/photo-1452780212940-6f5c0d14d848
- Pottery wheel — https://images.unsplash.com/photo-1493106641515-6b5631de4bb9
- Roasted coffee — https://images.unsplash.com/photo-1447933601403-0c6688de566e
- Skincare still life — https://images.unsplash.com/photo-1608571423902-eed4a5ad8108

Image license information: https://unsplash.com/license
