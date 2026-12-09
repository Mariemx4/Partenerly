# PostgreSQL, migrations and local fixtures

The running application uses **PostgreSQL 16**, Npgsql, EF Core and ASP.NET Core Identity. The authoritative schema is the EF model and [migrations](../src/Partnerly.Infrastructure/Migrations), not the planned SQL under `docs/architecture/02-database`.

## Files and responsibilities

| Location | Purpose |
| --- | --- |
| `schema.sql` | Generated, idempotent SQL reference exported from the application's EF migrations. Inspect it for schema review; normal application upgrades use EF migrations. |
| `seed/catalog.json` | Fictional Development workspaces, accounts and campaign/partnership fixtures |
| [SampleCatalog.cs](../src/Partnerly.Infrastructure/SampleCatalog.cs) | Idempotent Development seed loader, with Identity account creation and agency fixtures |
| [Migrations](../src/Partnerly.Infrastructure/Migrations) | Ordered schema changes, constraints, append-only triggers and EF model snapshot |

Compose runs a one-off `migrate` service as the database owner, then runs web as the restricted `partnerly_app` role with startup migrations disabled. Host Development profiles migrate before loading fixtures. Seeding requires Development and `Seed:Enabled=true`, and uses a transaction-scoped advisory lock. Existing accounts and workspace data are preserved; business fixtures load once. Demo credentials are listed in the [root README](../README.md#development-demonstration-accounts) and the [demo guide](../docs/DEMO-GUIDE.md).

For a local installation without fixtures, set `PARTNERLY_SEED_ENABLED=false` in an untracked `.env` before starting Compose. Existing records remain. The Development demo buttons will not create missing demo accounts.

## Entity-relationship diagram

The implementation-aligned ERD, keys, constraints and the C# → EF Core → PostgreSQL mapping are explained in [ERD.md](ERD.md).

## Implemented schema through V4b

| Area | Representative tables |
| --- | --- |
| Identity and access | `AspNetUsers` and Identity tables, `Workspaces`, `Memberships`, `Roles`, `Permissions`, `RolePermissions`, `Invitations`, `PlatformAdmins` |
| Campaigns and negotiation | `Campaigns`, `Proposals`, `OfferVersions`, offer deliverables and approvals |
| Partnership history | `Collaborations`, `Agreements`, deliverables, submissions, reviews, publications, results, completion and cancellation records |
| Finance | Payment obligations, reports, decisions, disputes and resolutions; separate agency fees, reports, decisions and disputes |
| Agencies | `Mandates`, immutable versions/permissions/decisions, `ClientAssignments`, invitation mandates, client details and creator network |
| Governance | `ModerationCases`, private evidence, internal notes, immutable decisions, `GovernanceDecisions`, `UserAccessStates`, workspace verification/status |
| Supporting data | Private file metadata and sharing links, versioned meetings/RSVPs, typed workspace notifications and per-user reads, profiles and preferences, append-only `AuditEntries` |

Legacy `Grants` are brand-to-brand publishing permissions; agency representation uses mandates. Amounts use `numeric(12,3)` and TND currency. Instants are UTC; deadlines and transfer dates use calendar dates. V4b adds terms acceptance, account export/deletion records, plans and subscriptions, notification email outbox delivery and file scan state.

## Migration workflow

Run these commands from the repository root using the pinned EF tool:

```sh
dotnet tool restore
dotnet ef migrations add YourChange --project src/Partnerly.Infrastructure --startup-project src/Partnerly.Web
dotnet ef migrations script --idempotent --project src/Partnerly.Infrastructure --startup-project src/Partnerly.Web --output database/schema.sql
```

Review generated migrations, including constraints and history triggers; run the full tests with PostgreSQL available. Exercise Up → Down → Up with representative pre-upgrade data in a disposable database. Never edit `schema.sql` manually or run the planned-model SQL against an application database.

V4a adds `ModerationCases`, `DisputeResolution` and `GovernanceControls`. Downgrade guards refuse to erase new dispute resolutions, agency-fee disputes, verification state or account-access decisions. EF commits migrations individually, so a multi-version downgrade is not an atomic restore operation. Keep verified database **and private-file** backups before deploying an upgrade; backup/restore scripts and a completed local drill are documented in the [security guide](../docs/security.md#backups-and-restore-v4b-e4). Pause all writers during capture; schedule encrypted off-host copies for production.

V4b production uses separate migration-owner and runtime roles in `compose.prod.yaml`. Run the one-off `migrate` step before starting or upgrading web to update schema and runtime grants. The runtime role has row access, no schema DDL, and cannot rewrite audit or migration history.

## Isolated preview and tests

The [V4aPreview launch profile](../src/Partnerly.Web/Properties/launchSettings.json) uses `partnerly_v4a_preview` and separate file storage, rather than the Docker app's `partnerly` database. Create it once with:

```sh
docker compose up -d db
docker compose exec -T db createdb -U partnerly partnerly_v4a_preview
```

Tests create/drop databases with generated names on the local Compose PostgreSQL server, or the server supplied by `PARTNERLY_TEST_POSTGRES`. Use a dedicated test server and test credentials, never production. Disabling fixtures or stopping the stack does not delete existing data.

## Illustrative photographs

The fictional seed catalog uses bundled portfolio photography; photos do not identify the fictional account holders. The images render offline from `src/Partnerly.Web/wwwroot/images/`.

- [Camera portfolio cover](https://images.unsplash.com/photo-1452780212940-6f5c0d14d848)
- [Pottery wheel](https://images.unsplash.com/photo-1493106641515-6b5631de4bb9)
- [Roasted coffee](https://images.unsplash.com/photo-1447933601403-0c6688de566e)
- [Skincare still life](https://images.unsplash.com/photo-1608571423902-eed4a5ad8108)

See the [Unsplash license](https://unsplash.com/license) and review asset licensing before your own public release.
