# Partnerly — demonstration guide

How to launch the application and run a live demonstration with the fictional Development data. Everything here was executed on 9 December 2026 against a fresh database; the screenshots in [screenshots/](screenshots/README.md) come from that run.

## 1. Launch

Prerequisites: Docker Desktop (Linux containers) and, for option B, the .NET 10 SDK.

**Option A — everything in Docker (simplest).**

```sh
docker compose up --build -d
```

Open <http://localhost:5080>. Mailpit (confirmation emails) is at <http://localhost:8025>.

**Option B — a clean demonstration database, without touching your existing data (recommended before a presentation).** This creates a *new, empty* database next to the existing one; the app migrates it and loads the fictional fixtures on first start.

```sh
docker compose up -d db mail clamav
docker compose exec -T db createdb -U partnerly partnerly_demo
dotnet run --project src/Partnerly.Web --launch-profile Partnerly -- --urls http://127.0.0.1:5090 "--ConnectionStrings:Partnerly=Host=127.0.0.1;Port=5434;Database=partnerly_demo;Username=partnerly;Password=local-partnerly"
```

Open <http://127.0.0.1:5090>. If `createdb` reports that `partnerly_demo` already exists, the database is already there: skip that line, or choose another name. Never drop a database you still need.

Check that the app is healthy: <http://127.0.0.1:5090/health> answers `Healthy`.

## 2. Demonstration accounts

Development only. All accounts use the password **`PartnerlyLocal!26`** (from `src/Partnerly.Web/appsettings.Development.json`). The sign-in page has one-click **Brand**, **Creator**, **Agency** and **Admin** buttons; the other accounts sign in with email and password.

| Workspace | Type | Email | Demo button | Seeded situation |
| --- | --- | --- | --- | --- |
| Maison Bloom | Brand | `maison@partnerly.example` | Brand | Owns *Winter skincare diary*; collaboration with Lina Studio in progress |
| Atelier Sable | Brand | `kiln@partnerly.example` | — | Owns *From wheel to table* (open, no proposal yet) |
| Lina Studio | Creator | `lina@partnerly.example` | Creator | Creator side of the collaboration |
| Ons Visuals | Creator | `ons@partnerly.example` | — | Represented by Grain Collective |
| Grain Collective | Agency | `grain@partnerly.example` | Agency | Active mandates for Maison Bloom and Ons Visuals; owns *A morning at the roastery* |
| Grain Collective (employee) | Agency | `sarah@partnerly.example` | — | Account manager assigned to Maison Bloom |
| Platform administrator | Staff | `admin@partnerly.example` | Admin | Moderation, governance and audit log |

The **Admin** button skips two-factor sign-in only because Development and `Demo:Enabled` are both on; production startup refuses these settings.

Use **two browser windows** (for example a normal and a private window) to show both parties of a negotiation at the same time.

## 3. Recommended live sequence (about 10 minutes)

| # | Account | Action | What to point out |
| --- | --- | --- | --- |
| 1 | — | Open `/` | Landing page, three audiences |
| 2 | Brand (Maison Bloom) | Sign in with the **Brand** button → Overview | Dashboard figures come from the database; "next priority" |
| 3 | Brand | **Campaigns → + New campaign**, fill title, brief, budget, deadline → *Publish* | `CampaignService.CreateAsync`, row in `Campaigns` |
| 4 | Creator (Lina Studio), 2nd window | **Opportunities** → *From wheel to table* → **Apply to campaign**: fee 980, one Reel, one Photo set (quantity 4), message → submit | New `Proposals` row and `OfferVersions` v1 |
| 5 | `kiln@partnerly.example` (Atelier Sable), 1st window | **Proposals** → the application → **Counteroffer**: fee 900, deposit 40 % → send | Version 2 is a new immutable row; v1 stays in **Negotiation history** |
| 6 | Creator | Open the proposal → **Accept terms** | One transaction creates the collaboration, agreement, deliverables, deposit 360.000 and balance 540.000 TND |
| 7 | Creator | In the new collaboration → **Deliverables → Submit** a link | `Submissions` row, deliverable becomes *Submitted* |
| 8 | Brand (Atelier Sable) | **Deliverables → Review** → approve, or request changes with feedback | `ContentReviews` row; only the latest submission can be decided |
| 9 | Brand | **Payments → Details** → report the deposit transfer | Partnerly records transfers, it never moves money |
| 10 | Creator | Confirm the payment report | `PaymentReportDecisions` row, obligation becomes *Paid* |
| 11 | Agency (Grain Collective) | Sign in with **Agency** → **Clients** | Agency acts for clients only through mandates and their permissions |
| 12 | Admin | Sign in with **Admin** → **Moderation**, **Audit log** | The negotiation, submission, review and payment actions from steps 4–10 appear in `AuditEntries` |
| 13 | any | Resize the window below 600 px | Mobile header menu and bottom navigation |

To show access control, copy the proposal URL from step 4 and open it as **Agency** or as **Ons Visuals**: an unrelated workspace receives **404**, not the page.

## 4. Main workflows, tables and source files

| Workflow | Tables written | Source files |
| --- | --- | --- |
| Sign-in and workspace context | `AspNetUsers`, `Memberships`, `Roles`, `RolePermissions` (read) | `Controllers/AccountController.cs`, `Security/Authorization.cs`, `Application/ActorResolver.cs` |
| Campaign creation | `Campaigns` | `Controllers/CampaignsController.cs`, `Application/CampaignService.cs`, `Domain/Campaign.cs` |
| Application and negotiation | `Proposals`, `OfferVersions`, `OfferDeliverables`, `Notifications`, `AuditEntries` | `Controllers/CampaignsController.cs` (`Apply`), `Controllers/PartnershipsController.cs`, `Application/PartnershipService.cs`, `Domain/Proposal.cs` |
| Acceptance | `Collaborations`, `Agreements`, `Deliverables`, `PaymentObligations` | `Application/PartnershipService.cs` (`AcceptAsync`), `Domain/Collaboration.cs` (`AgreementFactory`) |
| Deliverables | `Submissions`, `ContentReviews`, `Publications`, `PerformanceReports` | `Controllers/CollaborationsController.cs`, `Application/ContentService.cs`, `Domain/Content.cs` |
| Payments | `PaymentReports`, `PaymentReportDecisions`, `PaymentDisputes` | `Controllers/PaymentsController.cs`, `Application/PaymentService.cs`, `Domain/Payments.cs` |
| Agency mandates | `Mandates`, `MandateVersions`, `MandatePermissions`, `MandateDecisions`, `ClientAssignments` | `Controllers/ClientsController.cs`, `Controllers/AccessController.cs`, `Application/MandateService.cs`, `Domain/Mandates.cs` |
| Moderation and audit | `ModerationCases`, `GovernanceDecisions`, `AuditEntries` | `Controllers/ModerationController.cs`, `Controllers/GovernanceController.cs`, `Application/GovernanceService.cs` |

(`Controllers/…` is under `src/Partnerly.Web`, `Application/…` under `src/Partnerly.Application`, `Domain/…` under `src/Partnerly.Domain`.)

## 5. SQL queries for the demonstration

Open a SQL shell on the demonstration database (change the database name to `partnerly` for the Docker app's own data):

```sh
docker compose exec db psql -U partnerly -d partnerly_demo
```

PostgreSQL identifiers are quoted because EF Core keeps the C# casing. Enum values are stored as lowercase text (`in_progress`, `deposit`, …). Each query below was run successfully on 9 December 2026.

```sql
-- 1. Workspaces and their type
SELECT "Name", "Type", "City", "Status" FROM "Workspaces" ORDER BY "Type", "Name";

-- 2. Who belongs to which workspace, with which role
SELECT u."Email", w."Name" AS workspace, r."Code" AS role, m."Status"
FROM "Memberships" m
JOIN "AspNetUsers" u ON u."Id" = m."UserId"
JOIN "Workspaces" w ON w."Id" = m."WorkspaceId"
JOIN "Roles" r ON r."Id" = m."RoleId"
ORDER BY w."Name", u."Email";

-- 3. Campaigns with owner and state
SELECT c."Title", w."Name" AS owner, c."Budget", c."Currency", c."Deadline", c."IsDraft", c."IsOpen"
FROM "Campaigns" c JOIN "Workspaces" w ON w."Id" = c."OwnerId"
ORDER BY c."Deadline";

-- 4. Negotiation history: every offer version of every proposal
SELECT c."Title" AS campaign, p."Stage", v."VersionNo", a."Name" AS author, v."Fee", v."DepositPct", v."CreatedUtc"
FROM "OfferVersions" v
JOIN "Proposals" p ON p."Id" = v."ProposalId"
JOIN "Campaigns" c ON c."Id" = p."CampaignId"
JOIN "Workspaces" a ON a."Id" = v."AuthorId"
ORDER BY c."Title", v."VersionNo";

-- 5. Collaborations with the accepted version
SELECT c."Title" AS campaign, o."Name" AS brand, cr."Name" AS creator, col."Status", v."VersionNo" AS accepted_version, v."Fee"
FROM "Collaborations" col
JOIN "Agreements" ag ON ag."CollaborationId" = col."Id"
JOIN "OfferVersions" v ON v."Id" = ag."OfferVersionId"
JOIN "Proposals" p ON p."Id" = col."Id"
JOIN "Campaigns" c ON c."Id" = p."CampaignId"
JOIN "Workspaces" o ON o."Id" = col."OwnerId"
JOIN "Workspaces" cr ON cr."Id" = col."CreatorId";

-- 6. Deliverable tracking with submissions and reviews
SELECT d."Quantity", d."Type", d."Platform", d."DueOn", d."Status",
       s."VersionNo" AS submission, s."Link", r."Decision"
FROM "Deliverables" d
LEFT JOIN "Submissions" s ON s."DeliverableId" = d."Id"
LEFT JOIN "ContentReviews" r ON r."SubmissionId" = s."Id"
ORDER BY d."DueOn", s."VersionNo";

-- 7. Payment obligations (deposit / balance) and reports
SELECT po."Kind", payer."Name" AS payer, payee."Name" AS payee, po."Amount", po."Currency", po."DueOn", po."Status",
       pr."Method", pr."Reference", pr."TransferredOn"
FROM "PaymentObligations" po
JOIN "Workspaces" payer ON payer."Id" = po."PayerId"
JOIN "Workspaces" payee ON payee."Id" = po."PayeeId"
LEFT JOIN "PaymentReports" pr ON pr."ObligationId" = po."Id"
ORDER BY po."DueOn";

-- 8. Agency mandates and the permissions of the active version
SELECT ag."Name" AS agency, cl."Name" AS client, m."Status", mv."VersionNo", mv."RequiresApproval",
       string_agg(mp."PermissionCode", ', ' ORDER BY mp."PermissionCode") AS permissions
FROM "Mandates" m
JOIN "Workspaces" ag ON ag."Id" = m."AgencyId"
JOIN "Workspaces" cl ON cl."Id" = m."ClientId"
LEFT JOIN "MandateVersions" mv ON mv."Id" = m."ActiveVersionId"
LEFT JOIN "MandatePermissions" mp ON mp."VersionId" = mv."Id"
GROUP BY ag."Name", cl."Name", m."Status", mv."VersionNo", mv."RequiresApproval";

-- 9. Latest audit entries
SELECT "OccurredUtc", "Action", "EntityType", "Details" FROM "AuditEntries" ORDER BY "Id" DESC LIMIT 10;

-- 10. Applied EF Core migrations (25 expected)
SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";
```

To show that history is protected by the database itself (it will fail, which is the point):

```sql
UPDATE "OfferVersions" SET "Fee" = 1 WHERE "VersionNo" = 1;
-- ERROR:  OfferVersions is append-only
```

## 6. Known limitations

- Demo accounts, the shared password and the Admin button exist only in Development; seeded business fixtures load **once** per database, so a database already used for demos keeps whatever was done in it.
- Partnerly records payments but does not process them (no payment provider, no checkout).
- Social media statistics are self-reported; there is no Instagram/TikTok API integration.
- Locally, emails go to Mailpit, not to real inboxes.
- *Future features* in the sidebar (`/Soon/Future`) is an informational page listing planned work, not a feature.
- Public production launch still requires the open items of the [security checklist](security.md#pre-launch-checklist-not-finished-in-v0).
