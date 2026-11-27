# PostgreSQL and local data

Docker Compose creates a PostgreSQL 16 database named `partnerly`. The application uses Npgsql and EF Core. Database identifiers and Identity tables in `schema.sql` match the runnable code.

## Where data comes from

| File | Purpose |
| --- | --- |
| `schema.sql` | Idempotent PostgreSQL SQL generated from the included EF migrations. Use it for inspection or controlled manual application. |
| `seed/catalog.json` | Five fictional workspaces, three related campaign briefs, a negotiated collaboration, its conversation and a future meeting. |
| `../src/Partnerly.Infrastructure/SampleCatalog.cs` | Creates Identity accounts through UserManager, hashes passwords and connects fixtures using stable IDs. |
| `../src/Partnerly.Infrastructure/Migrations/` | Authoritative schema changes and EF model snapshot. |

The application applies migrations before loading fixtures. Startup checks the first stable profile ID under a transaction-scoped advisory lock. The seed transaction succeeds or rolls back as a unit. Restarting the app preserves user edits. Dates are relative to first initialization, so deadlines and meetings are useful on first launch.

The catalog uses illustrative businesses, reserved email domains, negotiated fees in TND and professional portfolio photography. The people and businesses are fictional. Photographs describe the work and do not identify account holders.

## Schema at a glance

| Tables | Relationship |
| --- | --- |
| `AspNetUsers`, `Profiles` | The profile shares its owner’s Identity GUID. Identity also maintains roles, claims and tokens. |
| `Campaigns`, `Proposals` | One owner publishes many briefs. A creator or agency may send one proposal per brief. |
| `OfferVersions` | Append-only scope and fee history. Acceptance uses the latest terms. |
| `Messages`, `Notifications` | Messages belong to the partnership. Each notification has one recipient and a partnership destination. |
| `Meetings`, `Reviews` | Meetings appear for both partners. Each side may leave one review per completed partnership. |
| `Grants` | A workspace owner invites a specific account to publish briefs. Invitation acceptance enables that action. |

Fees use `numeric(12,3)` for TND. All meeting times are UTC. Campaign deadlines are calendar dates. EF compares a proposal’s revision on update to detect stale decisions.

## Change the model

From the solution root, install the project-pinned EF command and regenerate both the migration and SQL snapshot after a model change.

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
