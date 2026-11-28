# Security

## Threat model (summary)

| Asset | Threats considered | Main controls |
| --- | --- | --- |
| Accounts | Credential stuffing, brute force, enumeration, session theft | Identity hashing, lockout 5/15 min, per-IP + per-email rate limits, identical messages, HttpOnly/Secure/Lax cookie, 8 h sliding expiry, 5 min security-stamp validation |
| Workspace data (briefs, proposals, messages, fees) | Cross-workspace access (IDOR), privilege escalation inside a workspace, stale membership | Server-resolved `ActorContext`, per-request membership check, permission in attribute **and** service, 404 for invisible records, no client-supplied ids/roles trusted |
| Team and roles | Granting more than you hold, removing the last owner, invitation replay | Grant ⊆ own permissions, owner never invitable, last-owner rule under row lock, hashed single-use 7-day tokens bound to the invited email |
| Platform moderation | Self-promotion to moderator | `PlatformAdmins` only via server command or seed; never through registration; audited |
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
- Cookie: HttpOnly, SameSite=Lax, Secure outside Development, 8-hour sliding expiry. The security stamp is re-validated every
  5 minutes, so a password change or reset (which rotates the stamp) signs out other sessions. Revoking a membership does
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

**Audit log** (`AuditEntries`: user, workspace, action, entity, id, IP, UTC time, short details)
- Workspace created, invitation created/accepted/revoked, membership role changed/revoked, publishing grant
  created/accepted/removed, workspace switch denied, proposal stage changes and counteroffers, payment reported/confirmed,
  moderation visibility changes, platform admin granted. V2b adds: payment rejected / disputed / dispute resolved, meeting
  scheduled / rescheduled / answered / cancelled, profile updated, workspace settings changed, password changed, email change
  requested / changed (never the values). V2a adds: agreement created (with deposit/balance), payment reported /
  confirmed, content submitted / reviewed / published, results reported, file uploaded / downloaded, completion confirmed,
  cancellation requested / answered, review written.
- Write-only from the app: `IAuditLog` has only `Record*` methods, and a database trigger rejects UPDATE, DELETE and TRUNCATE.

## Production deployment (compose.prod.yaml)

```powershell
New-Item -ItemType Directory -Force secrets
# 1. Database password and the matching connection string (keep both files out of version control).
# 2. Data-protection certificate:
$cert = New-SelfSignedCertificate -Subject "CN=partnerly-dataprotection" -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(5)
Export-PfxCertificate -Cert $cert -FilePath secrets\dataprotection.pfx -Password (Read-Host -AsSecureString "PFX password")
# 3. Put the same PFX password in secrets\dataprotection_password, then:
$env:PARTNERLY_HOST = "app.example.tn"; $env:PARTNERLY_PROXY_NETWORK = "172.18.0.0/16"; $env:PARTNERLY_SMTP_HOST = "smtp.example.tn"
docker compose -f compose.prod.yaml up -d --build
```

Terminate TLS at the reverse proxy and forward to `127.0.0.1:8080` with `X-Forwarded-For` and `X-Forwarded-Proto`.

## Pre-launch checklist (not finished in V0)

- [ ] Choose and configure a production SMTP relay with authentication/TLS (the mail client is plain `SmtpClient` without credentials today).
- [ ] MFA for platform admins (the planned model requires it). Re-authentication for high-risk actions.
- [ ] Run the database with a least-privilege runtime role, separate from the migration owner. Startup migrations currently run as the app user.
- [ ] Backups, restore drill, retention and privacy policy. Encryption at rest for the database volume.
- [ ] Centralized log shipping and alerting on auth failures, 429s and `workspace.switch_denied` audit entries.
- [ ] A distributed rate-limit store if more than one web instance runs (limits are in-memory per instance today).
- [ ] Audit-log reader for admins and an export/retention policy (the log can be written but not yet browsed).
- [ ] Publishing grants (`Grants`) are interim. Replace them with agency mandates and client assignments (V3) before agencies onboard real clients.
- [x] Notifications are filtered per reader by role (V2b B3); narrow roles see only the kinds they may read.
- [ ] Email delivery of notifications (preferences are stored, nothing is sent yet).
- [ ] Other sessions are signed out within the 5-minute stamp interval after a password/email change, not instantly. Lower
  the interval or add server-side session revocation if that is too long.
- [ ] Payment disputes can only be ended by the payee (received) or withdrawn by the opener; admin resolution is V4.
- [ ] Public profile images are served without per-request audit (by design: anyone may view them). Add caching headers/CDN
  only after a malware scanner exists.
- [x] Membership revocation no longer rotates the security stamp (V2a A0); it blocks only that workspace.
- [ ] Terms/privacy acceptance at registration (draft `terms_acceptances`) and account deletion/export.
- [ ] Dependency and container image scanning in CI (`dotnet list package --vulnerable --include-transitive` was clean at V0).
- [ ] **Malware scanning of uploads.** Files are allow-listed and signature-checked but not scanned (`ScanStatus = not_scanned`).
  Add an antivirus/CDR step (e.g. ClamAV sidecar) that quarantines files before they can be downloaded.
- [ ] Back up the `files` volume together with the database (file records point at blobs by key).
- [ ] External penetration test before public launch.
