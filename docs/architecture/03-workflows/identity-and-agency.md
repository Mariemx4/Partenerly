# Identity, teams and agency workflows
## 1. Universal login (production)
1. POST login with email/password only. Normalize email, validate rate limit, credential, verified email and active user. Use provider-managed authentication or Argon2id password hash. Return generic error on failure; no account enumeration. Never issue an admin role from a form.
2. Retrieve active memberships joined to active workspaces and roles. Zero: invitation acceptance / onboarding; one: open workspace; multiple: workspace selector, optional last workspace if still valid. Admin privileges read from platform_admins separately, protected by strong MFA.
3. Workspace switch verifies membership again; session identity remains the same. Do not infer account type from email domain or role selected by user. Context is selected by ID, server checked each request.
4. Logout/recovery: revoke relevant sessions, use one-time hashed expiring token; email reset notifies verified email. Provider owns token lifecycle if external auth; avoid duplicating secrets in application DB.
```mermaid
flowchart TD
 A[Email and password] --> B{Valid active user?}
 B -->|No| C[Generic error]
 B -->|Yes| D[Read active memberships]
 D --> E{Count}
 E -->|0| F[Invitations or onboarding]
 E -->|1| G[Open workspace]
 E -->|Many| H[Select workspace]
 H --> G
 G --> I[Authorize actions on server]
```
## 2. Independent registration
Verify personal email; choose workspace type only when creating a workspace. In one transaction insert workspace, matching subtype, owner membership and initial subscription/trial if configured; write terms acceptance and audit. Workspace may be private until profile complete. User can later create another workspace; confirm whether personal creator profiles should be restricted to one per user (open decision). On failure rollback; avoid incomplete active workspace. Last active owner invariant: lock workspace and reject revocation/demotion unless a replacement owner exists. Creator has only owner membership in MVP; no creator employees unless explicitly approved later.
## 3. Team invitation
Owner with team.invite selects email, permitted role and, for agency, client mandates. Check workspace plan capacity, count active + pending invitations, expire stale invitations first; lock workspace to avoid concurrent overbooking. Insert invitation with hashed random token and invitation_mandates after validating same agency and eligible client. Send notification after commit. On click: authenticate or register, verify exact normalized email, lock invitation, reject expired/revoked/used or wrong email; reject duplicate active membership; if reactivation authorized, reuse revoked membership. Check capacity again (convert pending reservation into active member). Activate membership and copy assignments only for still-active mandates; mark accepted and log in same transaction. Never grant owner through a regular invite unless a separate ownership-transfer flow is implemented. Pending invitation is not a membership. Role changes, suspension and revocation take effect on next API request; do not rely on stale JWT claims. Preserve content and audit. Work assignments must be reassigned or marked revoked. Personal sessions remain valid for other workspaces. All owner changes logged.
## 4. Agency delegation
Agency invites an existing verified professional workspace (or separately sends a link to create one; out-of-system invitation delivery requires a dedicated onboarding flow; not modeled as team invite). Create pending mandate + proposed version with capabilities, approval requirement, service fee/commission, start and end. Client owner reviews and accepts (direct membership with mandate.manage); lock mandate, validate actor belongs to represented workspace, mark version accepted and mandate active atomically. Require agency's declared activity to permit representation. Client can decline or revoke; revocation immediately denies delegated reads/writes, does not delete shared commercial obligations. To change terms create a pending version; previously accepted version remains active until new acceptance; supersede prior version in transaction. Prevent edits to accepted/superseded terms and permission grants (service or further DB trigger). One active mandate per agency/client pair. Multiple agencies may represent a client only if explicitly allowed; no automatic exclusive representation.
Agency owner sees permitted mandates; other employees require active client_assignments. Creator network entry is not authority. Direct client approval of a prepared offer is required where mandate says so; creator representation defaults to prior approval. Never allow one agency actor to accept both sides of a proposal; require independent contracting-party decisions and detect same-agency conflicts (default: no dual representation of a single partnership pending policy approval). The counterparty does not need to be an agency client. Every mutation writes actor_context with acting organization, represented organization, membership and exact mandate version. A revoked mandate remains referenced historically.
```mermaid
stateDiagram-v2
 [*] --> pending
 pending --> active : represented owner accepts
 pending --> declined
 active --> revoked
 active --> expired
```
## 5. Example lookup
```sql
SELECT w.id,w.type,w.name,r.code AS role,m.id AS membership_id
FROM partnerly.memberships m
JOIN partnerly.workspaces w ON w.id=m.workspace_id
JOIN partnerly.roles r ON r.id=m.role_id
JOIN partnerly.users u ON u.id=m.user_id
WHERE m.user_id=$1 AND m.status='active' AND w.status='active'
AND u.status='active' AND u.email_verified_at IS NOT NULL;
```
Sarah can have brand manager, agency manager and creator owner memberships without duplicate users. Agency client switching is not a login and does not create client memberships. In production, filters always derive from authorized scope, not demo IDs.
