# Security

## Threat model (summary)

| Asset | Threats considered | Main controls |
| --- | --- | --- |
| Accounts | Credential stuffing, brute force, enumeration, session theft | Identity hashing, lockout 5/15 min, per-IP + per-email rate limits, identical messages, HttpOnly/Secure/Lax cookie, 8 h sliding expiry, 5 min security-stamp validation |
| Workspace data (briefs, proposals, messages, fees) | Cross-workspace access (IDOR), privilege escalation inside a workspace, stale membership | Server-resolved `ActorContext`, per-request membership check, permission in attribute **and** service, 404 for invisible records, no client-supplied ids/roles trusted |
| Team and roles | Granting more than you hold, removing the last owner, invitation replay | Grant ⊆ own permissions, owner never invitable, last-owner rule under row lock, hashed single-use 7-day tokens bound to the invited email |
| Platform moderation | Self-promotion to moderator, stolen staff password | `PlatformAdmins` only via server command or seed; never through registration; audited; staff powers only with a two-factor sign-in (V4a) |
| Browser | XSS, clickjacking, CSRF, mixed content | Razor encoding only, strict CSP without inline code, `frame-ancestors 'none'`, global antiforgery + POST-only changes, HSTS + HTTPS redirect |
| Operations | Leaked secrets, debug output in Production, forged proxy headers | No secrets in committed Production config, Docker secrets, fail-fast startup checks, generic error page, forwarded headers only from configured proxies |
| Accountability | Repudiation, tampering with history | Append-only `AuditEntries` (no update/delete path; DB trigger rejects UPDATE/DELETE/TRUNCATE) |

## Controls in place

**Authentication (ASP.NET Core Identity)**
- Unique, confirmed email required to sign in. Passwords of 10+ characters with the Identity complexity rules.
- Lockout after 5 failures for 15 minutes, also for new users. A locked-out account cannot sign in even with the right password (tested).
- Login, register, forgot, resend and reset never reveal whether an account exists. Registering an existing email shows
  the normal page and emails the owner instead. Login does a dummy hash check for unknown emails.
- Reset with an unknown email shows the same message as a bad or expired token. Password-policy errors are shown the same way for both.
- Cookie: HttpOnly, SameSite=Lax, Secure outside Development, 8-hour sliding expiry. The security stamp is re-validated on
  every request (V4b E4; it was every 5 minutes before), so a password change or reset (which rotates the stamp) signs out
  other sessions immediately. Revoking a membership does
  **not** rotate the stamp: it removes that one workspace on the very next request (the membership is re-read per request),
  and the user's other workspaces and sessions keep working (tested in `SessionTests`).

**Authorization**
- Deny-by-default fallback policy. Every action is explicitly `[AllowAnonymous]` or carries a permission/sign-in attribute
  (reflection test). Permission codes are validated against the catalog.
- The current workspace comes from the cookie claim and is re-validated against `Memberships` on every request.
  Switching to a workspace without an active membership returns 404 and is audited.
- Services repeat every permission check and scope every query to the actor's workspace. Invisible records answer 404.
- Closed or expired campaigns are visible only to their owner and to workspaces that sent a proposal.
- Proposal transitions require the transition's own permission (`proposal.accept`, `content.submit`, `content.approve`,
  `collaboration.complete`) plus the domain's party check. Content review actions are marked with `content.submit` /
  `content.approve` themselves, not `proposal.read`, so brand content managers can review work (V2a A0). Payment reporting needs `payment.report` (payer) and confirmation
  needs `payment.confirm` (payee).

**Input and output**
- Data annotations on forms and length/range/format checks in services and the domain. Money is `numeric(12,3)` with a
  3-letter currency (TND). All timestamps are UTC. Delivery links must be absolute HTTPS URLs.
- Razor encoding only. No `Html.Raw`, inline `<script>`/`<style>`/`style=""` or `on*=` handlers (enforced by a test).
- CSP `default-src 'self'; img-src 'self' data:; style-src 'self'; script-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'`,
  plus `X-Content-Type-Options: nosniff`, `Referrer-Policy: strict-origin-when-cross-origin`,
  `Permissions-Policy: camera=(), microphone=(), geolocation=()`, `X-Frame-Options: DENY`, no `Server` header.
- Antiforgery validated globally on every unsafe method. The antiforgery cookie is SameSite=Strict.

**Files (V2a)**
- Uploads (submission files and the collaboration Files tab) are stored **outside wwwroot** under `Files:Root` (a Docker
  volume in compose) with a random 128-bit hex name. The original name is metadata only and never becomes a path; the store
  rebuilds every path from the key and checks it stays under the root. Startup refuses a root inside wwwroot in every environment.
- Allow-list: JPG, PNG, WEBP, PDF, MP4, MOV. Both the extension and the **file signature (magic bytes)** must match; a renamed
  file is rejected. SVG, HTML, scripts and archives are never accepted or served.
- Size caps from configuration (`Files:MaxVideoBytes` 50 MB, `Files:MaxOtherBytes` 10 MB, `Files:MaxFilesPerUpload` 5), counted
  while writing (a false declared length cannot bypass them); upload actions also cap the request at 120 MB.
- Names containing path separators, `..`, control characters or a leading dot are refused.
- Downloads only through `GET /Collaborations/Download/{collaboration}?fileId=` (collaboration.read): the service re-checks that
  the workspace is a party and that the file is shared in, or attached to a submission of, that collaboration (otherwise 404).
  Responses carry the verified Content-Type, `Content-Disposition: attachment` (inline only for images),
  `X-Content-Type-Options: nosniff`, `Content-Security-Policy: default-src 'none'; sandbox` and `Cache-Control: private, no-store`.
- Uploads are rate limited per user (`RateLimiting:UploadsPerUser`, 20/min). Uploads and downloads are audited
  (`file.uploaded` with size and SHA-256 prefix, `file.downloaded`). File records are append-only (database trigger).
- A failed save deletes the blobs it wrote, so no orphan files remain.

**Malware scanning (V4b E4)**
- Every upload is stored with `ScanStatus = pending`. It is scanned right after the upload commits when the scanner
  answers, otherwise by `FileScanWorker` (every `Files:Scanner:IntervalSeconds`). ClamAV runs as a compose service
  (`clamav/clamav:1.4.7`, clamd INSTREAM over TCP 3310). Only `clean` files are ever served: every download path
  (collaboration files, submissions, payment proofs, case evidence, public profile images) goes through
  `FileService.OpenAsync`/`OpenPublicAsync`, which answer 409 ("still being checked" / "blocked") for anything else.
- A scanner that is down, overloaded or over its stream limit is "unavailable": the file stays pending (never "clean").
- An infected file is marked `infected`, its blob is moved to `<Files:Root>/quarantine/` (outside the served store),
  the uploader gets a personal notification and `file.quarantined` is audited with the signature name.
- The `Files` trigger allows recording a verdict once (pending/not_scanned → clean/infected); a verdict cannot change.
  Files uploaded before V4b (`not_scanned`) are scanned by the worker before they can be downloaded again.
- `Files:Scanner:Mode = development-allow` (everything clean) exists only for local runs without ClamAV; startup refuses
  it outside Development and requires `Files:Scanner:Host`. Tests use an EICAR test scanner; the clamd protocol client is
  tested against a local fake clamd and, when `PARTNERLY_REQUIRE_CLAMAV=1`, the real daemon.
- clamd accepts INSTREAM data up to `StreamMaxLength` (100 MiB by default in ClamAV 1.4.7; verified: 49 MiB → OK, 110 MiB →
  connection closed). A bigger upload could never be scanned and would stay pending, so startup refuses upload caps above
  `Files:Scanner:MaxStreamBytes` (default 100 MiB). Raise that setting only together with clamd's `StreamMaxLength`.

**Least-privilege database (V4b E4)**
- Two roles: the **owner** (`partnerly`, used only by the one-off `migrate` step: `dotnet Partnerly.Web.dll migrate`)
  and the **runtime** role (`partnerly_app`, used by the web app). The migrate step applies migrations, creates or updates
  the runtime role (LOGIN, no superuser/createdb/createrole) and grants it `SELECT/INSERT/UPDATE/DELETE` on tables and
  `USAGE/SELECT` on sequences (also as default privileges for future tables). It revokes `CREATE` on the schema and
  `CREATE/TEMPORARY` on the database from PUBLIC, write access to `__EFMigrationsHistory`, and `UPDATE/DELETE/TRUNCATE`
  on `AuditEntries` (on top of its trigger). The runtime role owns nothing, so it cannot `ALTER`, `DROP`, `TRUNCATE` or
  drop a trigger (tested: the app works as that role; DDL and history writes are refused).
- `Database:MigrateOnStartup` is true only in Development (and the test hosts); compose and compose.prod run a `migrate`
  service that the web service waits for (`service_completed_successfully`). In compose.prod the owner connection
  string and the runtime password are separate secrets; the web container only gets the runtime connection string.
- The owner is the image's `POSTGRES_USER` (a superuser in the official image); restricting it further is a hosting
  decision (managed databases provide a non-superuser owner).

**History is append-only (V2a)**
- Offer versions and their deliverable specs, agreements, submissions, content reviews, publications, performance reports and
  file records reject UPDATE and DELETE in the database (`partnerly_append_only` trigger). Corrections add new records.
- Proposals, collaborations, deliverables and payment obligations carry a `Revision` concurrency token; stale forms and
  simultaneous decisions get a conflict message, never a silent overwrite.

**Transport and hosting**
- `UseHttpsRedirection` + HSTS (1 year, subdomains) outside Development. `/health` is exempt from the redirect so the container probe works over HTTP.
- Forwarded headers (`X-Forwarded-For`, `X-Forwarded-Proto`) trusted only from `ReverseProxy:KnownProxies` / `KnownNetworks`.
- Rate limits (built-in limiter, configurable under `RateLimiting`): auth posts per IP (20/min) and per email (8/15 min).
  Invitation sends and acceptances per user (20/min). `/api/v1` per user (120/min). Excess requests get 429.
- Data protection keys persist on a volume. Outside Development they are encrypted with a certificate (`DataProtection:CertificatePath`).
- Generic error and status pages. Exceptions are logged server-side with the trace id shown to the user as a reference.
  Passwords, tokens and tokenized links are never logged.
- Startup fails outside Development if a secret is missing, the development DB password is used, `Seed:Enabled` or
  `Demo:Enabled` is true, `Mail:Origin` is not HTTPS, or `AllowedHosts` is `*`.
- The container runs as the non-root `app` user with a `HEALTHCHECK`. In `compose.prod.yaml` the database is not published.

**Partnership authorization (V2a)**
- Collaborations, deliverables, submissions, files, meetings, payments and results are reachable only through a collaboration
  whose brand or creator workspace is the actor's; anything else is 404. Each action also requires its own permission and the
  right side (creator submits/publishes/reports results; brand reviews; payer reports, payee confirms; the other party answers a
  cancellation): the wrong side is 403.
- Brand content managers review content with `content.approve` and see no fees (no `finance.read`/`proposal.read`).
- Links entered by users (submissions, publications) must be absolute HTTPS URLs without credentials; they are rendered with
  `rel="noopener noreferrer nofollow"` and never fetched by the server (no SSRF).
- The activity timeline is built from records the viewer may read (amounts only with money access, payments only with
  `finance.read`), never from raw audit details.

**Payments, meetings, notifications, profiles (V2b)**
- Only the payer reports (`payment.report`), only the payee confirms/rejects (`payment.confirm`); either side disputes from its
  own side. Reports, decisions, disputes and resolutions are append-only (trigger); amounts are never edited. A confirm racing a
  reject has one winner (decision keyed by report id + obligation revision); confirming twice is harmless.
- Payment proof uses the V2a upload rules (images/PDF only) and downloads only for `finance.read` holders of payer or payee.
  Finances/Earnings, payment tabs and payment notifications require `finance.read`.
- Meetings exist only between the two parties of a collaboration (404 for anyone else); `calendar.manage` to schedule,
  reschedule, answer or cancel; links HTTPS only (never fetched); an answer to an older version is rejected; versions and
  answers are append-only.
- Notifications are filtered per reader at display time by kind → permission and by the workspace still being a party; read
  state per user; texts carry no amounts. Notifications written before V2b ("legacy") show only to roles that may see money.
- Settings: password change needs the current password, rotates the security stamp (other sessions out at their next stamp
  check, at most `ValidationInterval` = 5 min) and mails a notice. Email change needs the current password, sends a link to
  the new address (target address encrypted with Data Protection, token from Identity), confirms by POST only, tells the old
  address before and after, and answers the same way for taken addresses. Both are rate limited and audited.
- Profiles: images only (JPG/PNG/WEBP, signature-checked) served by `/Discover/Image` with the verified type, `nosniff` and
  `default-src 'none'; sandbox`, only for public profiles or the owner. Private profiles never appear in Discover (details and
  images 404); hidden rates are neither shown nor matched; the contact email is never public. Filter values are validated and
  unknown ones dropped. Saving needs `directory.save`; the return URL after saving is local only.

**Agencies acting for clients (V3)**
- **Effective permissions** of an agency member acting for a client = the member's agency role ∩ the client's **active,
  accepted mandate version** ∩ the delegable set; non-owners also need an active **client assignment**. `ActorResolver`
  re-reads membership, role, mandate status, version dates and assignment on every request; the client scope in the cookie is
  only a request, never authority. A forged or no-longer-allowed client id answers 404 and is audited (`workspace.scope_denied`).
- Never delegable: team, settings, subscription, mandates, completion, cancellation, reviews and confirming receipt of money.
  Team management always uses the member's own agency role (`RequireHomePermission`), so a client's team is never reachable.
- Records created for a client (campaigns, proposals, messages, results) belong to the **client workspace**; the audit entry
  records acting workspace, represented workspace, membership and exact mandate version.
- Revoking or expiring a mandate denies delegated reads and writes on the very next request (HTTP-tested); history,
  obligations and fee records stay. "Requires approval": an offer the agency prepares stays `client_approval`, invisible to the
  counterparty, until a direct client member approves it.
- **No dual representation:** an agency (or one person through two memberships) can never act on both sides of a
  partnership, a payment or an agency fee — blocked and tested. A client has at most one active agency (unique index).
- **Team (C4):** assignments only to active mandates of the actor's own agency that it may assign (owners: all; others: their
  own), else 404; roles above your own cannot be granted; the owner role is never invitable. Invitations may carry client
  mandates; at acceptance only those still active (and still assignable by the inviter) become assignments.
- **Agency fees (C5):** payer = client, payee = agency. `agency_fee.manage` to record (visible, usable mandate); only a direct
  client member with `payment.report` reports; only the agency role's `payment.confirm` confirms/rejects. Amount, currency,
  parties and terms are fixed by a database trigger; reports and decisions are append-only; a fee is never deleted (only a
  pending one is cancelled). Commission is never subtracted automatically. Agency fees, creator payments and client budgets
  are separate totals everywhere.
- **Finance and reports for agencies** appear only for clients whose mandate grants them **and** whose member role holds
  `finance.read` / `report.read` (and the assignment for non-owners); other clients never enter a total.
- **Report CSV export (C6):** POST + antiforgery, exactly the visible rows, every cell quoted and cells starting with
  `= + - @`, tab or CR prefixed with `'` (formula injection), audited (`reports.exported` with row ids), rate limited
  (`RateLimiting:ExportsPerUser`, 5/min). Results are labelled self-reported.

**Platform staff MFA and re-authentication (V4a D1)**
- Any account can turn on two-factor sign-in (TOTP authenticator through ASP.NET Identity). The QR code is a PNG rendered
  on the server into an `img` data URI (no script); the key is also shown for manual entry. Recovery codes (10) are shown
  once, with `Cache-Control: no-store`, and Identity stores only hashes; each works once.
- Sign-in with two-factor: the password step goes through Identity (`PasswordSignInAsync`, lockout on) and parks the user in
  Identity's short-lived two-factor cookie; the code step (`TwoFactorAuthenticatorSignInAsync` / recovery code) issues the
  real cookie with `amr=mfa`. Wrong authenticator codes, wrong recovery codes and wrong passwords all count towards the same
  5-failure / 15-minute lockout. The code step is rate limited per IP (auth policy) and per account (`AuthPerEmail`).
- **Staff powers:** `ActorResolver` reads the PlatformAdmins grant and applies it only if the request's cookie carries
  `amr=mfa` **and** the account still has two-factor enabled (re-read on every request). Otherwise `PlatformRole` is null
  and `StaffMfaRequired` is set (the layout links to Security). A password-only session stays blocked even after the account
  enrols elsewhere; turning two-factor off (or an admin reset) removes staff powers on the next request.
- The `amr` claim is carried through every cookie re-issue (workspace/scope switch, password/email change, the 5-minute
  security-stamp refresh), so nothing silently upgrades or downgrades a session.
- **Demo:** the Development demo button for the admin account adds a `partnerly:demo` marker that stands in for MFA only
  while the app runs in Development with `Demo:Enabled` (read per request; startup refuses Demo elsewhere). Tested: the same
  cookie is refused as soon as Demo is switched off.
- **Re-authentication:** `/Security/Confirm` checks the password (with lockout and a per-account limit) and sets
  `Partnerly.Reauth`, a Data Protection-encrypted HttpOnly, SameSite=Strict cookie with the user id and time, valid 5
  minutes (clock from `TimeProvider`). `[RequireRecentPassword]` guards actions (GET returns after confirming; a POST
  without it is not executed); `ActorContext.Reauthenticated` lets services repeat the check. Enrolling, new recovery codes
  and turning two-factor off all need it. Sign-out clears the cookie. Audited: `account.mfa_enabled`, `account.mfa_disabled`,
  `account.recovery_codes_generated`, `account.recovery_code_used`, `account.reauthenticated`, `account.reauthentication_failed`.

**Reports and moderation cases (V4a D2)**
- Members with `case.report` (never delegated to agencies) report a profile, agency, campaign, message or collaboration
  **they can see**: public profiles or partners, campaigns open to them or in a proposal of theirs, messages of their own
  partnerships sent by the other side, collaborations they are a party to. Anything else, and their own workspace, is 404.
- Reports are capped per member: `RateLimiting:ReportsPerUser` per minute (web) and `CaseRules.ReportsPerDay` (10 per 24 h,
  counted in the database). The same open report twice is refused.
- Evidence uses the V2a upload rules and is stored as private files linked only through `ModerationEvidence`: never
  reachable through collaboration downloads; `/Moderation/Evidence` is platform staff only and audited (`file.downloaded`
  with the case id).
- Reporters list and open only their own reports (`ReporterUserId`, not the workspace: colleagues do not see them) and see
  status and the decision's reason, never staff notes or staff names. The reported workspace learns only that a decision
  was taken (policy text, `case.decision`, readable with `workspace.manage`) and only when action was taken — never who
  reported. The reporter gets a personal `case.outcome` notification.
- Staff: queue, case page, notes, assignment and decisions need `IsModerator` (PlatformAdmins + MFA) in the attribute
  and the service. A staff member with an active membership in a workspace involved in the case can read it but cannot
  take or decide it. Stale case revisions answer 409.
- `ModerationNotes`, `ModerationDecisions` and `ModerationEvidence` are append-only (trigger); `ModerationCases` refuses
  DELETE and any change to reporter, subject, kind, category, description and creation time (trigger) — only status,
  assignee and revision move. Audited: `case.reported`, `case.assigned`, `case.note_added` (never the text), `case.decided`.

**Verification and suspension (V4a D4)**
- Direct workspace managers request verification with private evidence. Staff decisions are append-only; verified badges come only from a recorded review, never a plan. More-information requests accept further private documents.
- User suspension is stored separately from workspace status. Actor resolution checks user state on every request, and HTTP middleware blocks suspended users, including workspace selection. Workspace suspension removes only that workspace; other parties retain shared collaboration history marked suspended.
- Suspension/restoration and staff MFA reset require a five-minute password confirmation in the attribute and service, record immutable GovernanceDecisions and audit entries, and use locks/revisions. Self-suspension, deciding about your own workspace and suspending the last active administrator are refused.
- MFA reset invalidates the authenticator, hashed recovery codes and security stamp. Existing staff cookies lose powers on their next request because TwoFactorEnabled is re-read. The audit reader never emits raw Details or IP addresses.

**Terms, data export and account deletion (V4b E1)**
- Registration requires accepting the terms of use and privacy policy; `TermsAcceptances` (append-only) records user,
  document, version, UTC time and IP in the registration transaction. `Legal:TermsVersion` / `Legal:PrivacyVersion` name
  the current versions; `TermsGateMiddleware` checks every signed-in request and sends anyone who has not accepted the
  current versions to `/Legal/Accept` (pages) or answers 403 (API/POST). Sign-out, legal, account, security-confirmation
  and "Your data" pages stay open so a person can always leave, export or delete.
- **Export** (`/MyData`): POST + antiforgery, `[RequireRecentPassword]` and `ActorContext.Reauthenticated` in the
  service, `RateLimiting:ExportsPerUser` per minute and 3 per day. A ZIP of JSON built synchronously with a 25 MB cap:
  account (email, confirmation, two-factor flag), terms acceptances, notification preferences, memberships, messages the
  person wrote (`Messages.SentByUserId`, new in V4b — older messages were attributed only to a workspace and are not
  included), metadata of files they uploaded, reports they filed, and their own audit entries **without** the free-text
  details (which can name other parties). Never colleagues' messages or files, nor other workspaces' records (tested with
  a two-workspace user). The ZIP is stored privately under a random key; the link carries a 256-bit token of which only
  the SHA-256 is stored, works for the same signed-in person only, once (conditional update, so two clicks cannot both
  win) and for 15 minutes; the blob is deleted after the download. Both steps are audited.
- **Deletion** (`/MyData/Delete`): POST + antiforgery, recent password, typed `DELETE`, rate limited, audited
  (`account.deleted`). Blocked, with a message naming the workspace and what is open, while the person is the last active
  owner of a workspace with open collaborations, open/disputed payments or agency fees, or an active mandate, and for the
  last platform admin. Otherwise, in one transaction: memberships revoked and client assignments ended; workspaces the
  person alone owned are archived and unlisted; staff grants deactivated; preferences and pending exports removed; the
  Identity row is anonymized (`deleted-<id>@deleted.invalid`, no password, no two-factor, tokens/logins/claims removed,
  locked out, new security stamp); `UserAccessStates.DeletedUtc` blocks every existing session on its next request (the
  same check as a suspension); then the blobs below are deleted.
- **What deletion erases:** sign-in email and password, two-factor secrets and recovery codes, notification preferences,
  pending data exports, and files the person uploaded that **nobody else relies on** (not shared in a collaboration, not
  attached to a submission, not a payment proof, not moderation evidence, not the image of a workspace that stays
  active): their blob is deleted and the file row's name becomes `deleted-file` (`ErasedUtc` set). The `Files` trigger
  allows exactly that change and nothing else.
- **What deletion keeps, and why:** agreements, offers, submissions, payments and their reports/decisions/disputes,
  reviews, messages already sent, files the other party received, moderation cases and decisions, governance decisions and
  the audit log. Other parties and staff need them for their own records, accounting and accountability; they reference
  workspaces (not people) or an anonymized account id. Workspaces the person co-owned stay with the other owners.

**Plans and entitlements (V4b E2, no billing)**
- `Plans` (versioned, prices `numeric(14,3)` TND), `PlanEntitlements` (no row / null limit = not limited) and
  `Subscriptions` per workspace. Three internal **Launch** plans (no limits, never publishable: check constraint) are
  seeded by migration everywhere. The draft catalog of `proposed-plans.md` is loaded **only in Development** and is
  unpublished.
- `Plans:Enforce` is **false by default** (production): every workspace is on Launch until pricing is approved. With it
  on (Development), the active subscription's limits apply; a workspace without one stays on Launch. Draft plans can be
  assigned only with `Plans:AllowUnpublished` (startup refuses it outside Development). Only platform **admins** assign
  plans (`subscription.plan_assigned` audited); there is no checkout or payment provider.
- Limits are checked **in the services**, inside a transaction **after row-locking the workspace** (both parties, in a
  fixed order, when a collaboration is created), so simultaneous actions are serialized: team seats (active members +
  unexpired pending invitations; re-inviting an address replaces its own invitation), published active campaigns,
  active collaborations (both parties), proposals created per calendar month, and agency client workspaces
  (pending + active mandates). Two simultaneous invites for the last seat: one wins (tested in the service and over
  HTTP). Only new capacity-consuming actions are refused, with a clear message; after a downgrade, viewing, answering,
  closing and finishing existing work are never blocked.
- Settings → Plan (direct owners with `subscription.manage`, never delegated): current plan, usage vs limits and the
  read-only catalog marked "pricing not final".

**Notification emails and SMTP (V4b E3)**
- Transactional outbox: `PartnerlyDbContext.SaveChangesAsync` adds one `EmailOutbox` job for every notification added
  in the same unit of work, so a job exists only if the business change committed. `NotificationEmailSender` (hosted
  service, every `Mail:OutboxIntervalSeconds`) claims due jobs with a conditional update (safe with several instances),
  sends, and marks them sent; failures back off (1, 5, 15, 60 min) and stop as `failed` after 5 attempts. Mail problems
  never affect the business action. A job that partly succeeded is retried whole (a recipient may get a duplicate
  "you have a new …" email; no content is ever repeated).
- **Recipients are decided at send time**, not when the event happened: active members of the addressed workspace (or
  the single person for personal kinds), confirmed email, not suspended or deleted, category enabled in Settings →
  Notifications (the unsubscribe), and the notification still visible to them under the same rule as the bell (role
  permission for the kind, still a party, personal recipient). No email for anything the recipient can no longer see.
- Emails carry only "You have a new <category> on Partnerly" and a link to `/Workspace/Notifications`, which needs
  sign-in. Never amounts, titles, names or message text.
- SMTP: `Mail:Host`, `Mail:Port`, `Mail:EnableSsl` (STARTTLS), `Mail:Username`, `Mail:Password`. Startup refuses to run
  outside Development without TLS and credentials; compose.prod reads the password from the `smtp_password` secret.
  Locally the relay is Mailpit (tested end-to-end).

**Audit log** (`AuditEntries`: user, workspace, action, entity, id, IP, UTC time, short details)
- Workspace created, invitation created/accepted/revoked, membership role changed/revoked, publishing grant
  created/accepted/removed, workspace switch denied, proposal stage changes and counteroffers, payment reported/confirmed,
  moderation visibility changes, platform admin granted. V2b adds: payment rejected / disputed / dispute resolved, meeting
  scheduled / rescheduled / answered / cancelled, profile updated, workspace settings changed, password changed, email change
  requested / changed (never the values). V2a adds: agreement created (with deposit/balance), payment reported /
  confirmed, content submitted / reviewed / published, results reported, file uploaded / downloaded, completion confirmed,
  cancellation requested / answered, review written. V3 adds: mandate proposed / authorized / declined / revoked, scope
  switch denied, client details changed, proposal released / refused by client, client assigned / unassigned, agency fee
  recorded / reported / confirmed / rejected / cancelled, reports exported; delegated actions carry the acting workspace,
  membership and mandate version.
- Write-only from the app: `IAuditLog` has only `Record*` methods, and a database trigger rejects UPDATE, DELETE and TRUNCATE.

## Production deployment (compose.prod.yaml)

```powershell
New-Item -ItemType Directory -Force secrets
# 1. Database owner password (postgres_password + owner_connection_string, used only by the migrate step), the runtime
#    role password (app_db_password) and the web connection string for partnerly_app (connection_string), plus
#    smtp_password. Keep every file out of version control.
# 2. Data-protection certificate:
$cert = New-SelfSignedCertificate -Subject "CN=partnerly-dataprotection" -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(5)
Export-PfxCertificate -Cert $cert -FilePath secrets\dataprotection.pfx -Password (Read-Host -AsSecureString "PFX password")
# 3. Put the same PFX password in secrets\dataprotection_password, then:
$env:PARTNERLY_HOST = "app.example.tn"; $env:PARTNERLY_PROXY_NETWORK = "172.18.0.0/16"; $env:PARTNERLY_SMTP_HOST = "smtp.example.tn"
docker compose -f compose.prod.yaml up -d --build
```

Terminate TLS at the reverse proxy and forward to `127.0.0.1:8080` with `X-Forwarded-For` and `X-Forwarded-Proto`.

### Backups and restore (V4b E4)

Before `backup.sh` or `restore-check.sh`, stop every web instance and any other database/file writer. For a single Compose deployment, use `docker compose -f compose.prod.yaml stop web`; restart with `docker compose -f compose.prod.yaml start web` only after capture completes. The scripts copy database and files sequentially and do not stop writers themselves. A shared timestamp and checksums do not provide an atomic snapshot of a live deployment.

```bash
scripts/backup.sh compose.prod.yaml /srv/partnerly-backups        # db-<stamp>.dump + files-<stamp>.tgz + SHA256SUMS-<stamp>
scripts/restore-check.sh compose.prod.yaml /srv/partnerly-backups # drill: backup, restore into a scratch DB, compare, drop
scripts/restore.sh <db-dump> <new-database> [files.tgz] [compose]  # real restore into a NEW database (+ an empty files volume)
```

- The database (`pg_dump -Fc`) and the files volume (blobs and the quarantine folder) are always taken together under one
  stamp, with checksums: file records point at blobs by key, so one half without the other is not a usable backup.
- `restore.sh` refuses to restore into an existing database or a non-empty volume. After a restore, run the `migrate`
  step so the runtime role and its grants are current, then point the connection strings at the restored database.
- The drill was run on 2026-12-01 against the development stack: 73 tables restored with identical row counts, and a
  files archive restored into a fresh volume byte-for-byte (SHA-256 of every file compared).
- Scheduling, off-host copies, encryption of the copies and retention are hosting decisions and stay open below.
- `scripts/nightly-backup.sh compose.prod.yaml /srv/partnerly-backups` (for cron) wraps the above: it stops `web`, runs
  `backup.sh`, starts `web` again (also when the capture fails), copies the result with restic (encrypted before it
  leaves the host) to `RESTIC_REPOSITORY`, applies retention (`PARTNERLY_KEEP`, default 7 daily / 4 weekly / 3
  monthly), keeps two days locally and pings `PARTNERLY_HEARTBEAT_URL` only on success. Keep the restic password off
  the server too: without it the copies cannot be read.

### Logs for alerting

In Production the console log is JSON (`appsettings.Production.json`), one object per line, for a log collector.
Warnings carry what alerts need, with ids only (no email addresses, IPs or tokens): `Sign-in failed for user
{UserId}; locked out: {LockedOut}` (user id null for an unknown email), the same for two-factor codes, and
`Security event {AuditAction} ...` for the audit actions in `AuditActions.Alerting` (`workspace.switch_denied`,
`workspace.scope_denied`, `account.reauthentication_failed`, `file.quarantined`). 429 responses are not logged by the
app; take them from the reverse proxy's access log.

### CI (V4b E4)

`.github/workflows/ci.yml` (validated with actionlint 1.7.10): restore, build with warnings as errors, every test against
PostgreSQL 16 and Mailpit service containers (`-m:1`), `dotnet list package --vulnerable --include-transitive` (fails on
any finding), then `docker build` and a Trivy 0.35 image scan that fails on fixable HIGH/CRITICAL findings. Read-only token.

## Pre-launch checklist (not finished in V0)

- [x] Choose and configure a production SMTP relay with authentication/TLS. — V4b E3: `Mail:EnableSsl` + credentials
  (password from a Docker secret) are required at startup outside Development. Choosing the relay provider itself is a
  hosting decision.
- [x] MFA for platform admins (the planned model requires it). Re-authentication for high-risk actions. — V4a D1: TOTP via
  Identity; a PlatformAdmins grant counts only for a sign-in with `amr=mfa` while two-factor is still enabled (checked per
  request); "confirm your password" cookie valid 5 minutes (`[RequireRecentPassword]` + `ActorContext.Reauthenticated`).
- [x] Run the database with a least-privilege runtime role, separate from the migration owner. — V4b E4: one-off
  `migrate` step as owner; the web app runs as `partnerly_app` (rows only, no DDL) in compose and compose.prod.
- [x] Backups and a restore drill. — V4b E4: `scripts/backup.sh`, `restore.sh`, `restore-check.sh` (database + files
  volume, checksums); drill passed into a scratch database (see "Backups and restore").
- [ ] Backup scheduling, off-host copies, retention, and the final privacy policy text — hosting/legal decisions (the
  privacy page is a draft pending legal review). `scripts/nightly-backup.sh` covers scheduling, encrypted off-host
  copies and retention once a host and a restic repository are chosen.
- [ ] Encryption at rest for the database and files volumes — depends on the hosting provider (disk/volume encryption).
- [ ] Centralized log shipping and alerting on auth failures, 429s and `workspace.switch_denied` audit entries. — The app
  side is done (JSON logs and warnings, see "Logs for alerting"); shipping and alert rules need the logging platform.
- [ ] A distributed rate-limit store if more than one web instance runs (limits are in-memory per instance today). —
  Open: only needed once the hosting runs several instances (the outbox and scan workers are already multi-instance safe).
- [x] Audit-log reader — V4a D4: MFA staff can filter by actor, workspace, action and UTC dates; viewing is audited; raw details and IPs are omitted.
- [ ] Audit retention policy — Open (hosting/legal decision). V4b E1 lets each person export their own audit entries;
  staff can read and filter the log (V4a D4).
- [x] Agency publishing grants were replaced by mandates and client assignments (V3 C1). Team grants between brands remain (V1).
- [x] Workspace-level notifications — V4a D5: mandates, expiry, agency fees, assignments and governance events commit with the business change; display rechecks role, resource access and personal recipient.
- [x] Agency-fee dispute flow — V4a D3: either party disputes/escalates; immutable staff resolutions require a reason and accepted proof for paid.
- [x] Notifications are filtered per reader by role (V2b B3); narrow roles see only the kinds they may read.
- [x] Email delivery of notifications. — V4b E3: outbox + background sender with retries, recipients re-checked at
  send time, per-category opt-out, no private content.
- [x] Other sessions are signed out immediately after a password/email change. — V4b E4: the security stamp is validated
  against the database on every request (`ValidationInterval = 0`); password and email changes, MFA changes/resets,
  suspensions and account deletion rotate it, so every other session fails its next request (HTTP-tested with the
  production settings). The cookie refresh keeps the workspace, client-scope and sign-in-method claims.
- [x] Payment dispute administration — V4a D3: MFA staff can resolve an escalated case with accepted proof and a reason, or return it to pending; both parties notified.
- [ ] Public profile images are served without per-request audit (by design: anyone may view them), and only once the
  virus scan said clean (V4b E4). Caching headers/CDN remain a hosting decision.
- [x] Membership revocation no longer rotates the security stamp (V2a A0); it blocks only that workspace.
- [x] Terms/privacy acceptance at registration (draft `terms_acceptances`) and account deletion/export. — V4b E1:
  versioned acceptance with a per-request gate; re-authenticated, rate-limited, single-use own-data export; deletion with
  blockers, anonymization and erasure of files nobody else relies on (kept records listed above).
- [x] Dependency and container image scanning in CI. — V4b E4: GitHub Actions workflow with the vulnerable-package
  check and a Trivy image scan (see "CI"). The workflow runs once it is pushed.
- [x] **Malware scanning of uploads.** — V4b E4: ClamAV service; uploads stay pending and are never served before a
  clean verdict; infected files are quarantined, the uploader is told, the event is audited (EICAR HTTP test).
- [x] Back up the `files` volume together with the database. — V4b E4: one stamp, both halves, checksums, tested restore.
- [ ] External penetration test before public launch. — Open: to be commissioned against the hosted staging setup.

V4b implements accounts, SMTP notification delivery, malware scanning, restricted runtime database access, CI and backup/restore tooling. Remaining launch work requires hosting and legal decisions: provider configuration, consistent backup scheduling/off-host copies, privacy and retention policies, centralized alerts, distributed rate limits when needed, encryption at rest and an external penetration test. Public-image caching remains a hosting decision; images are served only after a clean scan.
