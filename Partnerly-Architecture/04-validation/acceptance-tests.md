# Acceptance criteria and release gate
All scenarios below are **required future tests** unless specifically covered by static inspection. Run SQL smoke test first, then backend integration/security tests with real database, and end-to-end browser tests. Use independent user identities, not frontend role switches. Reject deployment if any authorization negative test fails.

| ID | Scenario | Expected |
|---|---|---|
| AUTH-01 | Verified owner signs in | Universal login routes to own workspace |
| AUTH-02 | Unverified/suspended user or expired token | Denied; no private data |
| AUTH-03 | Same email case variation | Duplicate identity rejected |
| AUTH-04 | User belongs to two orgs | Selector shows only active memberships |
| AUTH-05 | Select arbitrary workspace ID | Denied; no existence leak |
| AUTH-06 | Password reset replay | Rejected; session policy enforced |
| TEAM-01 | Invite new employee, correct verified email accepts | One membership, role and assignments activated atomically |
| TEAM-02 | Wrong email/expired/revoked token | Denied |
| TEAM-03 | Two concurrent accepts / seat limit race | No duplicate and no overbooking |
| TEAM-04 | Remove last active owner | Denied unless transfer transaction |
| TEAM-05 | Remove employee | Access ends immediately; data retained |
| TEAM-06 | Assign invalid role/type or other agency's mandate | Constraint or service rejects |
| AG-01 | Pending/revoked/expired mandate | No delegated access |
| AG-02 | Active mandate but unassigned employee | Denied |
| AG-03 | Assigned employee, missing mandate permission | Denied including aggregate/exports |
| AG-04 | Creator-only agency sends to unrelated brand | Allowed as creator with proper authorization; no brand mandate required |
| AG-05 | Same agency attempts both party approvals | Denied under proposed policy |
| AG-06 | Revocation mid-session | Next read/write denied; historic attribution remains |
| AG-07 | Pending mandate revision | Old version governs until authorized swap |
| DISC-01 | Private/suspended profile and hidden rate card | Not returned publicly |
| CAMP-01 | Create campaign then creator apply | Correct ownership and one application |
| CAMP-02 | Uninvited creator views private campaign | Denied |
| CAMP-03 | Closed campaign application | Denied |
| PROP-01 | Send and counteroffer | Two immutable versions; old terms unchanged |
| PROP-02 | Agency sends before required client approval | Denied |
| PROP-03 | Accept stale version or own offer as receiver | Denied |
| PROP-04 | Concurrent accept vs counteroffer | One successful transition, other 409 |
| PROP-05 | Accepted proposal creates workspace twice | Unique initial proposal; exactly one agreement and installment schedule |
| PROP-06 | Campaign/app references wrong brand/creator | FK/service rejects |
| PROP-07 | Fee 1000.001 TND and 33.33% deposit | Exact rounded installments sum to fee |
| COL-01 | Creator submits v1, brand requests changes, creator v2 | v1 retained; v2 latest; feedback recorded |
| COL-02 | Review stale submission / unauthorized creator approval | Denied |
| COL-03 | Publish unapproved submission | Denied |
| COL-04 | Amendment accepted | Same collaboration, new agreement, preserve original |
| COL-05 | Financial amendment unresolved paid amount | Reject until explicit reconciliation |
| COL-06 | Complete with pending required task or unpaid obligation | Denied |
| COL-07 | Both parties confirm completion | Completed once; reviews enabled |
| COL-08 | Duplicate/early review or unrelated reviewer | Denied |
| COL-09 | Cancellation request | No automatic deletion/refund; audited decision |
| MSG-01 | Nonparticipant tries read/write | Denied incl. websocket and file URLs |
| MSG-02 | Two employees read same thread | Independent read cursors |
| CAL-01 | Reschedule then old RSVP | Stale RSVP rejected; new invitation pending |
| FIN-01 | Payer reports, payee confirms | Status paid only after valid confirmation |
| FIN-02 | Payer self-confirms or actor outside scope | Denied |
| FIN-03 | Duplicate payment report or confirmation | Idempotent or conflict; no duplicate revenue |
| FIN-04 | Agency fee vs client budget | Correct separate totals |
| FIN-05 | Client restricted financial fields | No disclosure via collaboration list, reports or exports |
| ADMIN-01 | Public user requests admin action | Denied |
| ADMIN-02 | Admin verification and dispute | Staff decision audited; no fabricated receipt |
| SUB-01 | Workspace plan of wrong type | FK rejects |
| SUB-02 | Downgrade with active contracts | Complete existing work; prevent new excess commitments |
| FILE-01 | Guessed file key, malicious MIME/URL | Denied/rejected, no SSRF |
| AUDIT-01 | Agency activity record | Actor identity + actual represented workspace + mandate version preserved |
| AUDIT-02 | Edit immutable offer or audit record | Trigger rejects |
| REG-01 | All prototype roles/pages mapped | No original module removed; traceability review signed off |

## Static checks performed
FK references exist, columns exist, referenced key declared unique/primary, tables defined before FK reference; explicit index names unique within PostgreSQL 63-character identifiers; migration and seed included. Not a substitute for database execution. Run smoke test in development before code generation. Mermaid diagrams not rendered in this environment. SQL rules across rows are explicitly delegated to service transactions; implement/test before production.
