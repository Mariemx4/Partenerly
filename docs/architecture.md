# Architecture

Partnerly is **one ASP.NET Core MVC application** (.NET 10) with server-rendered Razor views, EF Core on PostgreSQL 16 and
ASP.NET Core Identity. There is no SPA and no separate backend. The web pages and the future public API are
**two thin front doors over `Partnerly.Application`**: both resolve the same `ActorContext` and call the same service methods.

| Project | Responsibility | Depends on |
| --- | --- | --- |
| `Partnerly.Domain` | Entities and rules: workspaces, memberships, roles, invitations, proposal stage machine, money, role catalog | .NET only |
| `Partnerly.Application` | Use cases (services), permission checks, DTOs, typed results, audit log, `IPartnerlyData` (internal) | Domain, EF Core query API |
| `Partnerly.Infrastructure` | `PartnerlyDbContext` (Identity + business tables), migrations, registration transaction, Development seed loader | Application, Npgsql, Identity |
| `Partnerly.Web` | Controllers, Razor views, auth/permission attributes, security middleware, rate limits, SMTP, `/api/v1` | Application, Infrastructure |

## Workspaces, memberships and permissions

- A **workspace** is a brand, creator or agency (`Workspaces.Type`). Profile fields (name, city, specialty, bio, photo,
  listing) live on the workspace. Campaigns, proposals, messages, notifications, reviews and publishing grants point at a
  workspace, never at a user.
- A **membership** links a user to a workspace with one **role** and a status (`invited`, `active`, `revoked`). A partial
  unique index allows one live membership per (user, workspace); revoked rows stay as history.
- **Roles** are predefined per workspace type and map to **permission codes** (`RolePermissions`). Both are seeded by an EF
  migration (`HasData`) in every environment from `RoleCatalog`, which a test compares with
  `docs/architecture/02-database/002_seed_roles.sql`.
  - brand: owner, marketing_manager, content_manager, finance, viewer
  - agency: owner, account_manager, content_manager, finance, viewer
  - creator: owner
- **Invitations** are email-bound, single-use and expire after 7 days. Only a SHA-256 hash of the 256-bit token is stored.
  Nobody can invite to the owner role or grant a role holding permissions they do not hold themselves.
  The last active owner of a workspace cannot be removed or demoted (checked under a row lock).
- **Platform admins** (`PlatformAdmins`: admin / moderator) are separate from workspace roles and are never granted through
  registration. `dotnet Partnerly.Web.dll grant-moderator <email>` writes there.
- **Publishing grants** (`Grants`, Team) let another brand workspace publish briefs owned by yours, managed with
  `mandate.manage`. Agency grants became mandates in V3 (see below).

Migration `20261127104450_WorkspacesAndMemberships` renamed `Profiles` to `Workspaces` in place, keeping every id. It
created an active owner membership for each former profile owner and moved Identity "Moderator" role holders into `PlatformAdmins`.

## ActorContext: who is acting

```
request ─▶ cookie auth ─▶ ActorContextMiddleware ─▶ [RequirePermission] ─▶ controller ─▶ service(actor, request) ─▶ Result<T>
                          (re-reads membership,        (web check)                       (same check again,
                           role, permissions,                                             scoping, audit)
                           platform grant)
```

- The auth cookie holds the user id and the **current workspace id** (`partnerly:workspace` claim). On every request
  `ActorResolver` re-reads the active membership, the workspace status, the role's permissions and any platform-admin grant.
  A revoked membership or a suspended workspace means no workspace on the very next request.
- `ActorContext` = user id, workspace id, workspace type, membership id, role, permission codes, platform role, client IP.
  It is built only on the server. Ids and roles from the client are never trusted.
- Switching workspace is a POST to `/Workspace/Switch`. It re-checks the membership, audits denials, and re-issues the cookie with the new claim.
- Attributes on every controller action: `[RequirePermission("code")]`, `[RequireWorkspace]` (any role),
  `[RequirePlatformModerator]`, `[RequireSignedIn]` (choose a workspace, accept an invitation, sign out) or `[AllowAnonymous]`.
  The fallback policy denies anything unmarked. A reflection test fails the build if an action has none.
- **Every permission check also lives in the application service** (`actor.Has(Permissions.X)`), so the API and future
  front doors cannot bypass it. Transition-specific permissions (accept, submit, approve, complete, report/confirm payment)
  are decided in the service from the record's state.

## Services, DTOs and results

Controllers bind the form, call **one** service method with the `ActorContext` and map the typed result:

| Result | Web | API |
| --- | --- | --- |
| `Ok` | view / redirect with message | 200 JSON |
| `NotFound` (missing **or not visible**) | 404 | 404 |
| `Forbidden` (visible, permission missing) | 403 page | 403 |
| `ValidationFailed`, `Conflict` | message on the next page | 400 / 409 |

Services: `DirectoryService`, `WorkspaceService`, `CampaignService`, `PartnershipService` (negotiation, messages),
`CollaborationService` (workspace read model, payment obligations), `ContentService` (submissions, review, publication, results),
`FileService` (uploads/downloads), `CompletionService` (completion, cancellation, reviews), `PaymentService` (payment reports,
decisions, disputes, Finances/Earnings, invoice preview, proof download), `CalendarService` (calendar, versioned meetings and RSVP),
`NotificationService` (bell, list, per-user read state), `ProfileService` (my profile, images, socials, portfolio, rate card),
`RelationshipService` (saved profiles, past partners, reviews, preferences, workspace settings), `AccessService`, `TeamService`, `ModerationService`, `OnboardingService`, `PlatformAdminService`, `ActorResolver`,
`CaseService` (V4a: reports, the moderation queue, notes, assignment, decisions, evidence).
They take request records, return DTO records and never expose EF entities. `IPartnerlyData` (the DbSets) is
`internal` to Application/Infrastructure, so the web layer cannot query tables. A test also checks that no controller takes a `DbContext`.

Concurrency: `Revision` is an EF concurrency token on `Proposals`, `Collaborations`, `Deliverables`, `PaymentObligations` and `Meetings`
(every row two parties or two team members decide on). Stale form revisions and concurrent writes both return `Conflict`; unique
indexes (one agreement per version, one review per submission, numbered submissions/versions) make the loser of a race fail too.

## Partnership model (V2a)

```
Proposal ──< OfferVersion (immutable, numbered) ──< OfferDeliverable (spec)
   │ accept exact latest version (one transaction)
   ▼
Collaboration (id = proposal id) ──< Agreement (→ exact OfferVersion, immutable)
   ├──< Deliverable ──< Submission (immutable) ── ContentReview (immutable, one per submission)
   │                 ├──< Publication (HTTPS link)      └──< SubmissionFile ── File
   │                 └──< PerformanceReport (self-reported, versioned)
   ├──< PaymentObligation (deposit/balance, payer → payee)
   ├──< CollaborationFile ── File (stored outside wwwroot under a random key)
   ├──< CompletionDecision (one per party)
   └──< CancellationRequest ── CancellationDecision
```

- **Negotiation.** Every offer and counteroffer is a new `OfferVersion` with deliverable specs (type, platform, quantity, due
  date), dates, usage rights + duration, deposit %, included revisions, fee, message and optional expiry. The author of a version
  can never accept it; accepting names the version number (stale → 409); expired offers cannot be accepted or countered.
- **Accept** writes, in one `SaveChanges`: proposal stage, `Agreement` linked to the exact version, `Collaboration` (sharing the
  proposal id, so the conversation and links carry over), `Deliverable`s copied from the specs and `PaymentObligation`s
  (deposit = round(total × pct / 100, 3), balance = total − deposit, no zero rows).
- **Content.** Creator side submits (link and/or files) → brand side approves or requests changes (feedback required) → creator
  resubmits, within 1 + the agreement's included revisions. Only the latest unreviewed submission can be decided. Publication
  links (HTTPS) only for approved content; results are self-reported per published deliverable.
- **Ending.** Each party confirms completion once every deliverable is approved/published and every obligation is paid; both
  confirmations complete it. Either party may request cancellation; only the other answers. One review per side afterwards.
- **Side checks.** On top of the permission (`content.submit`, `content.approve`, `report.submit`, `collaboration.complete`,
  `collaboration.cancel`, `review.write`, `payment.report`, `payment.confirm`) the service checks that the actor's workspace is the
  right party; the wrong side is 403, a non-party is 404.
- **Append-only history.** A `partnerly_append_only` trigger rejects UPDATE/DELETE on versions, specs, agreements, submissions,
  reviews, publications, results, files, completion and cancellation decisions, and reviews.
- **Payments (V2b).** pending → reported (payer: method, reference, date, optional proof) → paid (payee confirms the exact
  report) or back to pending (payee rejects with a reason; the rejected report stays). Either side may dispute a pending or
  reported obligation; the payee ends it by confirming receipt, or the opener withdraws it (back to where it was). A dispute holds
  completion. `PaymentReports`, `PaymentReportDecisions` (key = report id: one answer per report), `PaymentDisputes` and
  `PaymentDisputeResolutions` are append-only. The V2a interim columns were migrated into reports and removed.

## Around the partnership (V2b)

- **Meetings.** `Meetings` (current state, revision) ──< `MeetingVersions` (immutable: title, UTC start, duration, time zone,
  HTTPS link, agenda, author) ──< `MeetingRsvps` (immutable, key = meeting + version + workspace). The party that did not propose
  the current version answers it; rescheduling adds a version and asks again; answers to older versions are rejected (409);
  cancelling keeps every version and answer. The calendar shows meetings, deliverable due dates and publication dates of the
  workspace's own collaborations (month, day and agenda views).
- **Notifications.** Written in the same `SaveChanges` as the change (so they exist only if it committed), addressed to the
  workspace with a kind. At display time each reader sees only the kinds their current role may read (`NotificationKinds.RequiredAny`)
  for partnerships the workspace is still a party to, with per-user read state (`NotificationReads`). Texts never contain amounts.
- **Profiles.** `WorkspaceCategories`, `WorkspaceLanguages` (fixed lists), `SocialAccounts` (self-reported followers),
  `PortfolioItems`, `RateCardItems` (creators; public only with `ShowRates`), avatar/cover file ids on `Workspaces`,
  `SavedProfiles` (workspace shortlist, attributed to the user), `UserPreferences` (per user; email choices stored, not sent).

## Agencies acting for clients (V3)

- **Mandates.** `Mandates` (agency, client, status, active version, revision) ──< `MandateVersions` (immutable terms:
  requires-approval, commission %, service fee, dates, note) ──< `MandatePermissions` (codes) and `MandateDecisions` (the
  client's immutable answer, key = version). New terms are a new version; the accepted one stays in force until the client
  answers. Revocation keeps every row.
- **Acting.** The cookie carries an optional client scope. `ActorResolver.ResolveAsync(user, agency, client)` rebuilds the
  actor as the client: `WorkspaceId` = client, `Permissions` = role ∩ mandate ∩ delegable, `Delegation` = agency, mandate,
  version, requires-approval and the member's own permissions (`Home*` members: `HomeWorkspaceId`, `HomePermissions`,
  `HasHome`). Services keep using `actor.Workspace`, so delegated work follows the same checks; agency-only features
  (Team, Finances, Clients, Creators) use the `Home*` view.
- **Team.** `ClientAssignments` (membership + mandate, active flag) decide which clients a non-owner may act for;
  `InvitationMandates` carry client mandates in a team invitation. The Team page's permission model is computed from
  `RoleCatalog.Functions`.
- **Agency fees.** `AgencyFees` (client pays agency, per mandate and version; amount fixed by trigger) ──< `AgencyFeeReports`
  ──< `AgencyFeeDecisions` (append-only), the same report → confirm/reject flow as V2b payments. `AgencyService.FinancesAsync`
  composes the agency Finances page: fees, the clients' creator payments and planning budgets, each read through the
  resolver as the client.
- **Reports.** `ReportService` adds up the latest self-reported results per collaboration; agencies get one view across the
  clients whose mandate grants reports; CSV export goes through `Csv` (formula-safe).
- **Clients / Creators.** `ClientDetails` (agency-side notes: contact, account manager, planning budget and fee) and
  `CreatorNetwork` (a shortlist that grants nothing).

## API

`/api/v1` is reserved for the public API. The only endpoint today is `GET /api/v1/workspaces/me` (cookie auth). It calls
`WorkspaceService.MineAsync`, the same method that renders `/Workspace/Select`, and a test checks both return the same data.
API requests get 401/403 status codes instead of login redirects and are rate limited.

## Request lifecycle of "accept proposal"

POST `/Partnerships/Accept/{id}` (form fields `version`, `revision`) → antiforgery filter → `ActorContextMiddleware` →
`[RequirePermission("proposal.accept")]` → `PartnershipService.AcceptAsync(actor, id, version, revision)`. The service loads the
proposal only if the actor's workspace is one of its two parties (otherwise 404), requires `proposal.accept` again, compares the
revision (409 if stale) and checks both parties' plans under workspace locks. `Proposal.Accept` refuses the author of the latest
version and any version number other than the latest; `AgreementFactory.Accept` builds the collaboration, agreement, deliverables
and payment obligations. These, the notification and the audit entries commit in one `SaveChanges`. Decline and withdraw use
`POST /Partnerships/Change/{id}` and `PartnershipService.ChangeStageAsync`. A step-by-step version of this trace is in the
[technical guide](TECHNICAL-GUIDE.md#11-one-complete-request-end-to-end-accepting-an-offer).

## Security rules applied everywhere

1. Every action requires sign-in unless explicitly public. Reads and writes are scoped to the current workspace and checked against a permission.
   Deny by default. A record that exists but is not visible answers 404.
2. Permission checks live in `Partnerly.Application`, so the web and the future API share them.
3. Never trust ids or roles from the client. Ownership is re-resolved on every POST.
4. Inputs are validated on the server (data annotations + service/domain checks). Money is `numeric(12,3)` + ISO currency. Times are UTC.
5. Output uses Razor encoding only: no `Html.Raw`, no `innerHTML` with user data, no inline scripts, styles or event handlers.
6. Antiforgery is global. State changes are POST only.
7. Same message whether an email or account exists. Generic error pages outside Development. No stack traces or SQL errors.
8. No secrets in committed Production config. Development values only in `appsettings.Development.json` / `compose.yaml`.
9. Sensitive actions write an append-only audit entry.
10. Every security rule has automated allowed and denied tests.
11. Existing protections are never weakened.

See [security.md](security.md) for the threat model, controls and the pre-launch checklist.

## Tests

| Project | Scope |
| --- | --- |
| `tests/Partnerly.Domain.Tests` | Proposal stage machine, invitation and role rules (no database) |
| `tests/Partnerly.Application.Tests` | Services against a throwaway PostgreSQL database: allowed/denied case per permission, side checks, races (simultaneous accepts/reviews/answers), append-only triggers, file validation, security fixes, audit, legacy-data migrations (Up → Down → Up), role seed |
| `tests/Partnerly.Web.Tests` | The real app on an in-memory server: controller conventions, HTTP auth behaviour, web/API parity, headers, HTTPS/HSTS, rate limits (incl. uploads), lockout, Production fail-fast, seed accounts, sessions, file upload/download headers, the V2a end-to-end partnership flow, the V2b payment flow (report → reject → report → confirm → completion) and meeting flow (invite → accept → reschedule → re-accept), password and email change, profile images, Discover filters, the V3 end-to-end agency flow (new terms → authorize → offer awaiting client approval → sent → accepted → agency fee reported and confirmed → revocation → 404 on the next request), scope forging, Team, agency Finances, Reports and CSV export |

The database tests need the compose PostgreSQL (`docker compose up -d db`). Point them elsewhere with
`PARTNERLY_TEST_POSTGRES`. Each test class creates and drops its own database.

## Planned vs built

`docs/architecture/` is the 76-table planned model. Implemented so far: the identity part (workspaces, memberships, roles,
permissions, invitations, platform admins), the audit log, campaigns, (V2a) proposal versions and specifications,
collaborations, agreements, deliverables, submissions, content reviews, publications, performance reports, files, payment
obligations, completion/cancellation decisions and reviews, and (V2b) payment reports with decisions and disputes, meetings
with versions and RSVPs, typed notifications with per-user reads, profile categories/languages/socials/portfolio/rate card,
saved profiles and user preferences. Differences from the draft DDL: amounts are `numeric(12,3)`; the collaboration id equals
the initial proposal id; reviews of submissions are separate rows instead of a status column; payment report decisions and
dispute resolutions are separate immutable rows (not a status column on the report); follower counts live on the social
account (no `audience_snapshots` history); categories are a fixed list in code (no `categories` table); invoice previews are
computed (no `invoice_records`); notifications are addressed to a workspace and filtered per reader (not one row per user).
V3 adds mandates with versions, permissions and decisions, client assignments, invitation mandates, client details, the
creator network and agency fees with reports and decisions. Differences from the draft: a mandate's terms are immutable
versions (no editable terms row); agency fees are their own tables (not payment obligations of a collaboration) and have no
dispute flow; report totals are computed (no `report_snapshots`). Moderation cases and subscriptions are V4.
V4a adds `ModerationCases` (reports, verification requests, escalated disputes) ──< `ModerationEvidence`, `ModerationNotes`
and `ModerationDecisions`, and workspace-level notifications (`Notifications.ProposalId` nullable, plus `RecipientUserId`
for personal kinds and `ResourceId`). Differences from the draft: case status values are open / in_review / resolved /
dismissed (the brief's vocabulary); decisions carry an outcome enum and the reason shown to the parties; internal notes are
their own append-only table (the draft had one `note` column on decisions); cases record the reported record as
(`SubjectType`, `SubjectId`) plus a captured label instead of `reported_actor_id`.
V4b adds `TermsAcceptances`, `DataExports`, `Messages.SentByUserId`, `Files.ErasedUtc` and `UserAccessStates.DeletedUtc`
(account export and deletion, `AccountService`), `Plans` / `PlanEntitlements` / `Subscriptions` with the internal Launch
plans (`PlanService`, `Entitlements` checked in the services under workspace locks), the `EmailOutbox`
(`NotificationMailService` + `NotificationEmailSender`) and malware scanning (`FileScanService`, `ClamAvScanner`,
`FileScanWorker`). Differences from the draft: subscriptions reference the workspace only (the workspace type is checked
in the service); there is no billing cycle logic or provider; plan prices are `numeric(14,3)` TND as drafted.
`docs/design/Partnerly-Responsive.html` is the approved visual design.

## V4a D3: dispute resolution

Payment and agency-fee disputes can be escalated to a moderation case. Staff never act as payer/payee: a moderated resolution has no acting workspace and creates no payee receipt decision. Paid requires an accepted transfer report, private proof and a recorded reason. Returning to pending sets old unanswered reports aside without deleting them. Both parties receive permission-filtered notifications. Staff belonging to either party cannot decide. EF migration: `20261130121001_DisputeResolution`; allowed/denied, evidence, append-only, concurrency and HTTP flows are tested.

## V4a D4: verification and independent suspension

`GovernanceService` supplies staff account search, agency oversight with active client mandates, a filtered read-only audit reader, verification and suspension. `UserAccessStates` is separate from `Workspaces.Status`; `GovernanceDecisions` is append-only. `Workspaces.Verification` and `GovernanceRevision` support reviewed badges and optimistic concurrency. Identity operations stay behind `IStaffAccountSecurity` in Infrastructure. The runtime checks user access on every request; counterparties retain collaboration history. Migration `20261130122053_GovernanceControls` is tested Up → Down → Up with existing memberships and agreements preserved.

Rollback safety: the V4a migrations refuse a downgrade that would erase newly written dispute resolutions, agency-fee disputes, verification state or account-access decisions. Pre-V4 memberships, agreements, payments and notifications are exercised through Up → Down → Up in isolated databases. For an installation already using governance, restore a pre-upgrade backup into a separate database rather than deleting its history. EF applies each migration in its own transaction; do not use a multi-version downgrade as a substitute for restoring a backup.

The `V4aPreview` launch profile uses `partnerly_v4a_preview`, port 5085 and separate file storage. Create that database on the local compose PostgreSQL before `dotnet run --project src/Partnerly.Web --launch-profile V4aPreview`. It never points at the Docker web app's `partnerly` database.

Cancellation conflicts can be reported from a collaboration with a pending or declined cancellation. They use the existing private report/evidence/decision controls and appear under the dedicated queue kind. Staff decisions record policy guidance only; they never create a party's cancellation acceptance or change the collaboration's commercial state.

## V4a D5: workspace notifications

Mandate proposals, authorization, decline and revocation, agency-fee records/reports/decisions/disputes, and client assignments now write workspace notifications in the business transaction. Verification, moderation outcomes and suspension/restoration use the same path. Readers recheck their current permissions, direct membership, mandate/fee relationship and agency assignment; personal assignment/case notices never reach colleagues. Removed-assignment notices use generic text with no client content. Notifications contain no amounts.

`MandateExpiryWorker` checks accepted-version end dates each minute. `MandateExpiryService` locks the agency workspace, rechecks expiry and records at most one notice per accepted version and recipient; permissions expire immediately in ActorResolver independently of this worker. D5 uses the notification columns added by D2 and needs no additional migration. Notification writes become visible only after a successful commit; failed business transactions publish nothing. Email remains V4b.
