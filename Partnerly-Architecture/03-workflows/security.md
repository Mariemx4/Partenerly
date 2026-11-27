# Authorization contract (mandatory backend implementation)
## Trust boundary
Only trusted server code accesses database tables. Migration owner is separate from runtime role; do not grant browser, public or anonymous DB access. Scope every read, write, search, aggregate, file download, WebSocket subscription and notification. UI navigation is not authorization. No generic unrestricted CRUD endpoints. Use parameterized queries. Auth middleware verifies signed session, active user and verified email. For high-risk operations reauthenticate; platform staff require separate explicit admin grant and MFA. Never trust an actor_id, membership_id or mandate supplied by client as proof of authorization.

## Decision algorithm
```
authorize(user_id, acting_workspace_id, represented_workspace_id, permission, resource):
  assert authenticated, verified and active user
  m = active membership(user_id, acting_workspace_id)
  assert active workspace and role contains permission
  if acting_workspace_id != represented_workspace_id:
    assert acting type agency and represented type brand or creator
    mandate = active nonexpired mandate(acting, represented)
    version = current accepted mandate version with valid dates
    assert permission in version grants AND delegatable allowlist
    assert owner OR active assignment(m, mandate)
    assert represented workspace active
  assert resource owned by or explicitly shared with represented workspace
  assert specific action valid for represented party, status and current version
  assert plan entitlement where required; never disable existing legal obligations
  return server-created actor_context for mutation
```
Never delegate team management, subscription management, workspace ownership or platform admin rights via mandate; client privacy/settings and mandate acceptance require direct client owner. Contract acceptance/payment receipt/completion and reviews require actual party authorization; use direct owner/finance actor by default, with explicitly agreed delegation only if later approved. Do not accept an offer for both parties. Restrict organization role permission to valid workspace types. The role seed is a proposed baseline; a role grant is necessary but not sufficient. In particular finance.read does not authorize payment.report or payment.confirm on the wrong side; campaign.read does not allow unrelated private campaigns. Profile visibility rules apply for directory, reviews and portfolios; public data does not include owner/member emails, commercial prices, private files or contact data. Public rate card only if enabled.

## Access matrix
- Public: active, public, discoverable profiles; public rate cards/portfolio/reviews; published plans. No private campaigns/proposals.
- Direct Brand: own campaigns/applications; own side proposals/collaborations, its conversations, events and obligations.
- Direct Creator: open public or invited private campaigns; own applications, own offers, collaborations and records.
- Agency: own team/fees, permitted client scope from mandate, assigned clients and employee role. All-client dashboard is union of allowed clients, no implicit access to restricted data. Do not expose third-party client records via joins. For creator representation, discover unrelated brands publicly; operate as creator.
- Admin: use case-specific authorization and audited staff access, not unrestricted application user browsing; separate privacy/security policy. Handle moderation and verification only as assigned.

## Additional data safety
Return 401 for absent/invalid auth, 403 for valid auth lacking permission (404 where resource existence must be concealed); 409 for stale/invalid transition. Avoid raw identifiers as security. Private files: authorize via specific sharing table, signed URL with short lifetime, scan uploaded objects, size/MIME restrictions, sanitize filenames; don't fetch arbitrary user links server-side (SSRF). Log security failures without credentials. Notifications scoped per user, suppress sensitive content after revocation. Sessions and tokens expire, rate limit auth and messaging. Encrypt transit/storage; retention/backup/restore policy before production. No public RLS defined in draft SQL; if implementing with direct-to-database APIs, require deny-by-default RLS and security tests before enabling access.

## Permission catalog (draft seed)
- `workspace.manage` — Edit organization profile and settings
- `team.invite` — Invite a member
- `team.manage` — Change memberships
- `subscription.manage` — Manage plan
- `directory.read` — Discover and read public directory
- `directory.save` — Save profiles
- `campaign.read` — View campaigns
- `campaign.create` — Create campaign
- `campaign.update` — Edit campaign or review applications
- `application.send` — Apply to campaign
- `proposal.read` — View proposals
- `proposal.send` — Create or counteroffer
- `proposal.accept` — Accept commercial terms
- `mandate.manage` — Approve or revoke agency delegation
- `client.assign` — Assign agency members to mandates
- `collaboration.read` — View shared collaboration
- `deliverable.manage` — Add operational tasks
- `content.submit` — Submit content and publication
- `content.approve` — Review content
- `file.share` — Share files
- `message.read` — Read conversation
- `message.send` — Send message
- `calendar.read` — Read calendar
- `calendar.manage` — Manage events and RSVP
- `finance.read` — Read financial data
- `payment.report` — Report transfer
- `payment.confirm` — Confirm receipt
- `agency_fee.manage` — Manage agency service records
- `report.read` — Read results
- `report.submit` — Report results
- `collaboration.complete` — Confirm completion
- `collaboration.cancel` — Request cancellation
- `review.write` — Leave review
- `case.report` — Report issue

## Seeded roles
- **brand:owner**: `directory.read`, `directory.save`, `campaign.read`, `proposal.read`, `collaboration.read`, `message.read`, `message.send`, `calendar.read`, `calendar.manage`, `report.read`, `file.share`, `case.report`, `campaign.create`, `campaign.update`, `proposal.send`, `content.approve`, `deliverable.manage`, `finance.read`, `payment.report`, `payment.confirm`, `workspace.manage`, `team.invite`, `team.manage`, `subscription.manage`, `mandate.manage`, `proposal.accept`, `collaboration.complete`, `collaboration.cancel`, `review.write`
- **brand:marketing_manager**: `directory.read`, `directory.save`, `campaign.read`, `proposal.read`, `collaboration.read`, `message.read`, `message.send`, `calendar.read`, `calendar.manage`, `report.read`, `file.share`, `case.report`, `campaign.create`, `campaign.update`, `proposal.send`, `content.approve`, `deliverable.manage`
- **brand:content_manager**: `directory.read`, `collaboration.read`, `content.approve`, `file.share`, `message.read`, `message.send`, `calendar.read`, `calendar.manage`, `report.read`
- **brand:finance**: `finance.read`, `payment.report`, `payment.confirm`
- **brand:viewer**: `directory.read`, `campaign.read`, `proposal.read`, `collaboration.read`, `calendar.read`, `report.read`
- **agency:owner**: `directory.read`, `directory.save`, `campaign.read`, `proposal.read`, `collaboration.read`, `message.read`, `message.send`, `calendar.read`, `calendar.manage`, `report.read`, `file.share`, `case.report`, `campaign.create`, `campaign.update`, `application.send`, `proposal.send`, `content.approve`, `content.submit`, `deliverable.manage`, `report.submit`, `finance.read`, `payment.report`, `payment.confirm`, `workspace.manage`, `team.invite`, `team.manage`, `subscription.manage`, `mandate.manage`, `proposal.accept`, `collaboration.complete`, `collaboration.cancel`, `review.write`, `client.assign`, `agency_fee.manage`
- **agency:account_manager**: `directory.read`, `directory.save`, `campaign.read`, `proposal.read`, `collaboration.read`, `message.read`, `message.send`, `calendar.read`, `calendar.manage`, `report.read`, `file.share`, `case.report`, `campaign.create`, `campaign.update`, `application.send`, `proposal.send`, `content.approve`, `content.submit`, `deliverable.manage`, `report.submit`
- **agency:content_manager**: `directory.read`, `collaboration.read`, `content.approve`, `file.share`, `message.read`, `message.send`, `calendar.read`, `calendar.manage`, `report.read`, `content.submit`, `report.submit`
- **agency:finance**: `finance.read`, `payment.report`, `payment.confirm`, `agency_fee.manage`
- **agency:viewer**: `directory.read`, `campaign.read`, `proposal.read`, `collaboration.read`, `calendar.read`, `report.read`
- **creator:owner**: `directory.read`, `directory.save`, `campaign.read`, `proposal.read`, `collaboration.read`, `message.read`, `message.send`, `calendar.read`, `calendar.manage`, `report.read`, `file.share`, `case.report`, `application.send`, `proposal.send`, `content.submit`, `report.submit`, `finance.read`, `payment.report`, `payment.confirm`, `workspace.manage`, `team.invite`, `team.manage`, `subscription.manage`, `mandate.manage`, `proposal.accept`, `collaboration.complete`, `collaboration.cancel`, `review.write`
