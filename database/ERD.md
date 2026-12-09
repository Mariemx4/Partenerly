# Database — entity-relationship model

This page explains the database that the application actually creates. The **schema authority is the EF Core model and its migrations** in [`src/Partnerly.Infrastructure/Migrations`](../src/Partnerly.Infrastructure/Migrations) (25 migrations). The diagrams below are generated from the model snapshot `PartnerlyDbContextModelSnapshot.cs` by [`docs/diagrams/tools/erd_from_snapshot.py`](../docs/diagrams/tools/erd_from_snapshot.py), so no table is drawn that the application does not create.

A migrated database has **79 tables**: 7 ASP.NET Core Identity tables (`AspNetUsers`, `AspNetRoles`, …), 71 business tables and EF's `__EFMigrationsHistory`. The planned model in [`docs/architecture/02-database`](../docs/architecture/02-database/README.md) is a separate design draft (76 planned tables) and must not be run against an application database.

## Core ERD (presentation view)

22 tables that carry the main business lifecycle. Columns recording *which workspace acted* (for example `ReviewerWorkspaceId`) and the many "which user acted" columns are left out here for readability; they are all in the [full ERD](../docs/diagrams/rendered/erd-full.svg).

![Core ERD](../docs/diagrams/rendered/erd-core.png)

Source: [docs/diagrams/erd-core.mmd](../docs/diagrams/erd-core.mmd) (GitHub renders it). Full schema: [erd-full.mmd](../docs/diagrams/erd-full.mmd) · [SVG](../docs/diagrams/rendered/erd-full.svg) · generated SQL reference [schema.sql](schema.sql).

## Main tables

| Table | Primary key | Main foreign keys | Meaning |
| --- | --- | --- | --- |
| `AspNetUsers` | `Id` (uuid) | — | Login accounts (ASP.NET Core Identity) |
| `Workspaces` | `Id` | `CreatedBy` → users | A brand, creator or agency (`Type` column) |
| `Memberships` | `Id` | `UserId`, `WorkspaceId`, `RoleId` | A user's role in a workspace |
| `Roles`, `Permissions`, `RolePermissions` | `Id` / `Code` / (`RoleId`, `PermissionCode`) | — | Predefined roles per workspace type and their permission codes |
| `Campaigns` | `Id` | `OwnerId` → `Workspaces` | A brief published by a brand (or an agency for a client) |
| `Proposals` | `Id` | `CampaignId`, `CreatorId` → `Workspaces` | One negotiation between a campaign owner and a creator |
| `OfferVersions` | `Id` (bigint) | `ProposalId`, `AuthorId` | Each offer and counteroffer (immutable) |
| `OfferDeliverables` | `Id` | `OfferVersionId` | Deliverable specifications of a version |
| `Messages` | `Id` | `ProposalId`, `SenderId` | Conversation of a proposal / collaboration |
| `Collaborations` | `Id` = proposal id | `Id` → `Proposals`, `OwnerId`, `CreatorId` | The private shared workspace after acceptance |
| `Agreements` | `Id` | `CollaborationId`, `ProposalId`, `OfferVersionId` | Exactly which version was accepted (immutable) |
| `Deliverables` | `Id` | `CollaborationId`, `AgreementId`, `SourceSpecId` | Work items copied from the accepted specs |
| `Submissions`, `ContentReviews` | `Id` | `DeliverableId` / `SubmissionId` | Creator submissions and brand decisions (immutable) |
| `PaymentObligations` | `Id` | `CollaborationId`, `AgreementId`, `PayerId`, `PayeeId` | Deposit and balance owed |
| `PaymentReports` | `Id` | `ObligationId`, `ProofFileId` | Off-platform transfers reported by the payer (immutable) |
| `Mandates`, `MandateVersions`, `MandatePermissions` | `Id` / `Id` / (`VersionId`, `PermissionCode`) | `AgencyId`, `ClientId` | What an agency may do for a client |
| `Notifications` | `Id` (bigint) | `RecipientId` → `Workspaces`, `ProposalId` | In-app notifications |
| `AuditEntries` | `Id` (bigint) | none (deliberately) | Append-only security and business log |

## Association tables

| Table | Composite primary key | Links |
| --- | --- | --- |
| `RolePermissions` | (`RoleId`, `PermissionCode`) | roles ↔ permissions (many-to-many) |
| `MandatePermissions` | (`VersionId`, `PermissionCode`) | mandate versions ↔ permissions |
| `ClientAssignments` | (`MembershipId`, `MandateId`) | agency employees ↔ client mandates |
| `InvitationMandates` | (`InvitationId`, `MandateId`) | team invitations ↔ client mandates |
| `CollaborationFiles`, `SubmissionFiles`, `ModerationEvidence` | (owner id, `FileId`) | records ↔ private files |
| `SavedProfiles` | (`WorkspaceId`, `SavedWorkspaceId`) | workspace shortlist |
| `CompletionDecisions` | (`CollaborationId`, `PartyWorkspaceId`) | one completion confirmation per party |
| `WorkspaceCategories`, `WorkspaceLanguages` | (`WorkspaceId`, value) | multi-valued profile fields |

`Memberships` is also an association between users and workspaces, but it has its own `Id` because a user can leave and rejoin (revoked rows stay as history).

## Important constraints

| Constraint | Where | Business rule |
| --- | --- | --- |
| Unique (`CampaignId`, `CreatorId`) | `Proposals` | One negotiation per creator per campaign |
| Unique (`ProposalId`, `VersionNo`) | `OfferVersions` | Versions are numbered 1, 2, 3… without gaps or duplicates |
| Unique `ProposalId`, unique `OfferVersionId` | `Agreements` | One agreement per collaboration, pointing at exactly one version |
| PK = FK `Collaborations.Id → Proposals.Id` | `Collaborations` | A proposal becomes at most one collaboration, keeping its id |
| Unique (`AgreementId`, `Kind`) | `PaymentObligations` | At most one deposit and one balance |
| Unique `SubmissionId` | `ContentReviews` | One decision per submission |
| Partial unique (`UserId`, `WorkspaceId`) where `Status <> 'revoked'` | `Memberships` | One live membership per user and workspace |
| Partial unique `ClientId` where `Status = 'active'` | `Mandates` | A client has at most one active agency mandate |
| `CHECK "AgencyId" <> "ClientId"` | `Mandates`, `AgencyFees` | An agency cannot represent itself |
| `CHECK "DepositPct" BETWEEN 0 AND 100`, `"EndsOn" >= "StartsOn"`, `"Fee" >= 0` | `OfferVersions` | Valid commercial terms |
| `CHECK "Quantity" > 0` | `OfferDeliverables`, `Deliverables` | No empty deliverables |
| `numeric(12,3)` + `character(3)` currency, default `TND` | all amounts | Tunisian dinar with three decimals |
| `Revision` concurrency token | `Campaigns`, `Proposals`, `Collaborations`, `Deliverables`, `PaymentObligations`, `Meetings`, … | Two simultaneous decisions cannot both win (EF raises a concurrency error, the service answers 409) |
| Trigger `partnerly_append_only()` | 33 history tables, e.g. `OfferVersions`, `Agreements`, `Submissions`, `PaymentReports`, `AuditEntries` | UPDATE and DELETE are rejected by PostgreSQL itself |

## Principal relationships in words

1. A **workspace** has many **memberships**; each membership gives one user one **role**, and a role grants a fixed set of **permission** codes.
2. A brand **workspace** owns **campaigns**. A creator answers a campaign with a **proposal**. Every offer or counteroffer is a new immutable **offer version** with its **deliverable specs**.
3. When the receiving party accepts the latest version, one transaction creates the **collaboration** (same id as the proposal), the **agreement** pointing at that exact version, the **deliverables** and the **payment obligations** (deposit + balance).
4. Each deliverable collects numbered **submissions**; each submission gets at most one **content review**.
5. Each obligation collects **payment reports** from the payer; the payee confirms or rejects each report once. Partnerly records transfers; it never moves money.
6. An **agency workspace** acts for a **client workspace** only through an active **mandate** whose current **version** lists the delegated permissions.

## From C# class to PostgreSQL row

```
C# entity (Domain)         EF Core mapping (Infrastructure)              PostgreSQL (via Npgsql)
---------------------      -------------------------------------------   -----------------------------
public sealed class        model.Entity<Campaign>(c => {                  CREATE TABLE "Campaigns" (
  Campaign {                 c.HasOne(x => x.Owner).WithMany()              "Id" uuid PRIMARY KEY,
  Guid Id;                     .HasForeignKey(x => x.OwnerId);              "OwnerId" uuid NOT NULL
  Guid OwnerId;              c.Property(x => x.Budget).HasPrecision(12,3);    REFERENCES "Workspaces",
  decimal Budget;            c.Property(x => x.Revision)                    "Budget" numeric(12,3), …
  int Revision; … }            .IsConcurrencyToken(); })                  );
```

- **Domain** classes (`src/Partnerly.Domain`) are plain C# with no database code.
- **`PartnerlyDbContext`** (`src/Partnerly.Infrastructure/PartnerlyDbContext.cs`) extends `IdentityDbContext<IdentityUser<Guid>, IdentityRole<Guid>, Guid>` and configures tables, keys, indexes, checks and enum-to-text conversions in `OnModelCreating`.
- **Migrations** are generated with `dotnet ef migrations add` and contain the SQL changes plus hand-written parts such as the append-only triggers. Startup (Development) or the Compose `migrate` service applies them.
- **Npgsql** is the ADO.NET/EF Core provider that turns LINQ into PostgreSQL SQL and maps `Guid → uuid`, `DateOnly → date`, `DateTime (UTC) → timestamp with time zone`.
- The application layer only sees the `IPartnerlyData` interface (DbSets + transactions), so controllers never query tables directly.

See the [migration workflow](README.md#migration-workflow) for adding a change, and [docs/DEMO-GUIDE.md](../docs/DEMO-GUIDE.md#5-sql-queries-for-the-demonstration) for verified SELECT queries.
