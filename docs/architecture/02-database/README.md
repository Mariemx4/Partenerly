# Relational and physical architecture

> **Planned schema, not the application database.** This reference includes concepts beyond the implemented V4b scope. The running V4b application uses PostgreSQL 16, ASP.NET Core Identity and EF Core migrations; see the [actual database guide](../../../database/README.md) and [implemented architecture](../../architecture.md). Never apply this folder's SQL to an application database.
## Decisions
- PostgreSQL 15+, schema `partnerly`; UUID primary keys, explicit FKs, normalized junctions. Workspace-type composite keys prevent invalid role/profile links. TND numeric(14,3) avoids binary floating point; currency fixed to TND in MVP. Use `timestamptz` for instants, local dates for business deadlines, IANA display timezone for calendar. JSONB only for flexible demographics/audit snapshots, not core relationships.
- Brand and Creator are the contracting parties; an agency acts on behalf of one party via active mandate. Campaign ownership remains Brand even if agency creates it. A creator-only agency can negotiate with any brand; do not require an agency mandate from the counterparty. Scope is represented workspace + relevant resource participants. Employee attribution is immutable via actor_contexts; user identity derives from membership. Do not delete historical memberships.
- Derived values (dashboard counts, available budget, follower summary, earnings, reviews averages, progress, relationships) are computed from authorized records, not duplicated totals. For performance add projections only with reconciliation. Use latest accepted agreement per collaboration, latest submission per deliverable, latest report per collaboration. Distinguish historical accepted amounts from outstanding current commitments.
- Foreign keys default to NO ACTION: archive/revoke rather than hard-delete records. Plan a privacy retention/anonymization process with legal review; immutable business/audit records must not retain unnecessary personal data. Do not store payment credentials, raw invitation tokens, raw refresh tokens or plaintext passwords.
- Full text search can be added via generated tsvector/GIN after real query patterns are measured; present indexed filters on workspace type/location/verification. Review indexes using EXPLAIN on realistic data; redundant FK indexes can be consolidated before production.

## Optional: inspect the draft in a disposable scratch database
These commands exercise only the historical draft model. They are not installation instructions for Partnerly. Run from `docs/architecture` against a new, empty scratch database on a disposable PostgreSQL server; never use the application or production database.
```bash
createdb partnerly_model_scratch
psql -X -v ON_ERROR_STOP=1 -d partnerly_model_scratch -f 02-database/001_schema.sql
psql -X -v ON_ERROR_STOP=1 -d partnerly_model_scratch -f 02-database/002_seed_roles.sql
psql -X -v ON_ERROR_STOP=1 -d partnerly_model_scratch -f 04-validation/smoke-test.sql
```
These migrations are intentionally one-time, not idempotent. Never drop a production schema to rerun them. Set up restricted DB roles and a trusted backend authorization layer before exposing the API. The migration has no production RLS policies; do not connect a browser directly to tables. All SQL statements below use parameter binding. Read `03-workflows/security.md` for mandatory policies.

## Physical ER diagrams
Each `.mmd` file describes a module; outside entities are shown as stubs. Composite FK labels name the local key columns. Physical multiplicity is approximate for composite unique keys; SQL constraints and UML business cardinalities take precedence. The draft SQL defines this proposed model; application EF migrations define the implemented schema. The following diagrams are also embedded for Markdown viewers with Mermaid support.

### Identity
```mermaid
erDiagram
  AUTH_IDENTITIES {
    uuid id PK
    uuid user_id FK
    text provider
    text provider_subject
    text password_hash
    timestamptz created_at
  }
  AUTH_TOKENS {
    uuid id PK
    uuid user_id FK
    text purpose
    text token_hash
    timestamptz expires_at
    timestamptz consumed_at
    timestamptz created_at
  }
  INVITATIONS {
    uuid id PK
    uuid workspace_id FK
    text workspace_type FK
    uuid role_id FK
    text email
    uuid invited_by_membership_id FK
    uuid accepted_by FK
    text token_hash
    text status
    timestamptz expires_at
    timestamptz accepted_at
    timestamptz created_at
  }
  MEMBERSHIPS {
    uuid id PK
    uuid user_id FK
    uuid workspace_id FK
    text workspace_type FK
    uuid role_id FK
    text status
    uuid invited_by FK
    timestamptz joined_at
    timestamptz revoked_at
  }
  PERMISSIONS {
    text code PK
    text description
  }
  PLATFORM_ADMINS {
    uuid user_id PK, FK
    text role
    uuid granted_by FK
    boolean active
    timestamptz granted_at
  }
  ROLE_PERMISSIONS {
    uuid role_id PK, FK
    text permission_code PK, FK
  }
  ROLES {
    uuid id PK
    text workspace_type
    text code
    text name
  }
  SESSIONS {
    uuid id PK
    uuid user_id FK
    text refresh_token_hash
    timestamptz expires_at
    timestamptz revoked_at
    timestamptz created_at
  }
  TERMS_ACCEPTANCES {
    uuid user_id PK, FK
    text document_type PK
    text document_version PK
    timestamptz accepted_at
  }
  USER_PREFERENCES {
    uuid user_id PK, FK
    text locale
    text timezone
    boolean email_notifications
    uuid last_workspace_id FK
  }
  USERS {
    uuid id PK
    text email
    text first_name
    text last_name
    text avatar_url
    text phone
    timestamptz email_verified_at
    text status
    timestamptz created_at
    timestamptz updated_at
  }
  WORKSPACES {
    uuid id PK
    text type
    text name
    text slug
    text logo_url
    text cover_url
    text bio
    text city
    char country_code
    text website_url
    text visibility
    boolean discoverable
    text status
    text verification_status
    uuid created_by FK
    timestamptz created_at
    timestamptz updated_at
  }
  USERS ||--o{ AUTH_IDENTITIES : "user_id"
  USERS ||--o{ AUTH_TOKENS : "user_id"
  USERS ||--o{ SESSIONS : "user_id"
  USERS ||--o{ WORKSPACES : "created_by"
  ROLES ||--o{ ROLE_PERMISSIONS : "role_id"
  PERMISSIONS ||--o{ ROLE_PERMISSIONS : "permission_code"
  USERS ||--o{ MEMBERSHIPS : "user_id"
  USERS o|--o{ MEMBERSHIPS : "invited_by"
  WORKSPACES ||--o{ MEMBERSHIPS : "workspace_id, workspace_type"
  ROLES ||--o{ MEMBERSHIPS : "role_id, workspace_type"
  USERS o|--o{ INVITATIONS : "accepted_by"
  WORKSPACES ||--o{ INVITATIONS : "workspace_id, workspace_type"
  ROLES ||--o{ INVITATIONS : "role_id, workspace_type"
  MEMBERSHIPS ||--o{ INVITATIONS : "invited_by_membership_id, workspace_id"
  USERS ||--o| USER_PREFERENCES : "user_id"
  WORKSPACES o|--o{ USER_PREFERENCES : "last_workspace_id"
  USERS ||--o{ TERMS_ACCEPTANCES : "user_id"
  USERS ||--o| PLATFORM_ADMINS : "user_id"
  USERS o|--o{ PLATFORM_ADMINS : "granted_by"
```

### Profiles
```mermaid
erDiagram
  AGENCY_PROFILES {
    uuid workspace_id PK, FK
    text workspace_type FK
    text agency_type
    text registration_number
    text business_address
    text contact_email
    text phone
  }
  AUDIENCE_SNAPSHOTS {
    uuid id PK
    uuid social_account_id FK
    bigint followers
    numeric engagement_pct
    jsonb demographics
    text source
    timestamptz measured_at
    timestamptz created_at
  }
  BRAND_PROFILES {
    uuid workspace_id PK, FK
    text workspace_type FK
    text industry
    text contact_name
    text registration_number
    text business_address
    text contact_email
    text target_audience
  }
  CATEGORIES {
    uuid id PK
    text name
    text slug
  }
  CREATOR_PROFILES {
    uuid workspace_id PK, FK
    text workspace_type FK
    numeric starting_rate
    text availability
    boolean show_rates
    text portfolio_url
  }
  MEMBERSHIPS {
    uuid id "external entity; see other module"
  }
  PORTFOLIO_ITEMS {
    uuid id PK
    uuid workspace_id FK
    text title
    text description
    text media_url
    text external_url
    integer sort_order
    boolean is_public
    timestamptz created_at
  }
  RATE_CARDS {
    uuid id PK
    uuid creator_workspace_id FK
    text service
    numeric amount
    char currency
    boolean active
    timestamptz created_at
  }
  SAVED_PROFILES {
    uuid workspace_id PK, FK
    uuid saved_workspace_id PK, FK
    uuid saved_by_membership_id FK
    timestamptz saved_at
  }
  SOCIAL_ACCOUNTS {
    uuid id PK
    uuid workspace_id FK
    text platform
    text handle
    text url
    timestamptz created_at
  }
  WORKSPACE_CATEGORIES {
    uuid workspace_id PK, FK
    uuid category_id PK, FK
  }
  WORKSPACE_LANGUAGES {
    uuid workspace_id PK, FK
    text language_code PK
  }
  WORKSPACES {
    uuid id "external entity; see other module"
  }
  WORKSPACES ||--o{ BRAND_PROFILES : "workspace_id, workspace_type"
  WORKSPACES ||--o{ CREATOR_PROFILES : "workspace_id, workspace_type"
  WORKSPACES ||--o{ AGENCY_PROFILES : "workspace_id, workspace_type"
  WORKSPACES ||--o{ WORKSPACE_CATEGORIES : "workspace_id"
  CATEGORIES ||--o{ WORKSPACE_CATEGORIES : "category_id"
  WORKSPACES ||--o{ WORKSPACE_LANGUAGES : "workspace_id"
  WORKSPACES ||--o{ SOCIAL_ACCOUNTS : "workspace_id"
  SOCIAL_ACCOUNTS ||--o{ AUDIENCE_SNAPSHOTS : "social_account_id"
  WORKSPACES ||--o{ PORTFOLIO_ITEMS : "workspace_id"
  CREATOR_PROFILES ||--o{ RATE_CARDS : "creator_workspace_id"
  WORKSPACES ||--o{ SAVED_PROFILES : "workspace_id"
  WORKSPACES ||--o{ SAVED_PROFILES : "saved_workspace_id"
  MEMBERSHIPS ||--o{ SAVED_PROFILES : "saved_by_membership_id, workspace_id"
```

### Agency
```mermaid
erDiagram
  ACTOR_CONTEXTS {
    uuid id PK
    uuid membership_id FK
    uuid acting_workspace_id FK
    uuid represented_workspace_id FK
    uuid mandate_id FK
    uuid mandate_version_id FK
    timestamptz created_at
  }
  AGENCY_MANDATES {
    uuid id PK
    uuid agency_workspace_id FK
    uuid represented_workspace_id FK
    text represented_type FK
    text status
    uuid created_by_membership_id FK
    timestamptz created_at
  }
  AGENCY_PROFILES {
    uuid id "external entity; see other module"
  }
  CLIENT_ASSIGNMENTS {
    uuid membership_id PK, FK
    uuid mandate_id PK, FK
    uuid agency_workspace_id FK
    uuid assigned_by_membership_id FK
    text status
    timestamptz assigned_at
  }
  CREATOR_NETWORK {
    uuid agency_workspace_id PK, FK
    uuid creator_workspace_id PK, FK
    uuid added_by_membership_id FK
    timestamptz created_at
  }
  CREATOR_PROFILES {
    uuid id "external entity; see other module"
  }
  INVITATION_MANDATES {
    uuid invitation_id PK, FK
    uuid mandate_id PK, FK
  }
  INVITATIONS {
    uuid id "external entity; see other module"
  }
  MANDATE_PERMISSIONS {
    uuid mandate_version_id PK, FK
    text permission_code PK, FK
  }
  MANDATE_VERSIONS {
    uuid id PK
    uuid mandate_id FK
    integer version_no
    boolean requires_approval
    numeric commission_pct
    numeric service_fee
    timestamptz starts_at
    timestamptz ends_at
    text status
    uuid proposed_by_membership_id FK
    uuid accepted_by_membership_id FK
    timestamptz accepted_at
    timestamptz created_at
  }
  MEMBERSHIPS {
    uuid id "external entity; see other module"
  }
  PERMISSIONS {
    uuid id "external entity; see other module"
  }
  WORKSPACES {
    uuid id "external entity; see other module"
  }
  AGENCY_PROFILES ||--o{ AGENCY_MANDATES : "agency_workspace_id"
  WORKSPACES ||--o{ AGENCY_MANDATES : "represented_workspace_id"
  WORKSPACES ||--o{ AGENCY_MANDATES : "represented_workspace_id, represented_type"
  MEMBERSHIPS ||--o{ AGENCY_MANDATES : "created_by_membership_id, agency_workspace_id"
  AGENCY_MANDATES ||--o{ MANDATE_VERSIONS : "mandate_id"
  MEMBERSHIPS ||--o{ MANDATE_VERSIONS : "proposed_by_membership_id"
  MEMBERSHIPS o|--o{ MANDATE_VERSIONS : "accepted_by_membership_id"
  MANDATE_VERSIONS ||--o{ MANDATE_PERMISSIONS : "mandate_version_id"
  PERMISSIONS ||--o{ MANDATE_PERMISSIONS : "permission_code"
  MEMBERSHIPS ||--o{ CLIENT_ASSIGNMENTS : "membership_id, agency_workspace_id"
  AGENCY_MANDATES ||--o{ CLIENT_ASSIGNMENTS : "mandate_id, agency_workspace_id"
  MEMBERSHIPS ||--o{ CLIENT_ASSIGNMENTS : "assigned_by_membership_id, agency_workspace_id"
  INVITATIONS ||--o{ INVITATION_MANDATES : "invitation_id"
  AGENCY_MANDATES ||--o{ INVITATION_MANDATES : "mandate_id"
  AGENCY_PROFILES ||--o{ CREATOR_NETWORK : "agency_workspace_id"
  CREATOR_PROFILES ||--o{ CREATOR_NETWORK : "creator_workspace_id"
  MEMBERSHIPS ||--o{ CREATOR_NETWORK : "added_by_membership_id, agency_workspace_id"
  WORKSPACES ||--o{ ACTOR_CONTEXTS : "represented_workspace_id"
  MEMBERSHIPS ||--o{ ACTOR_CONTEXTS : "membership_id, acting_workspace_id"
  AGENCY_MANDATES o|--o{ ACTOR_CONTEXTS : "mandate_id, acting_workspace_id"
  AGENCY_MANDATES o|--o{ ACTOR_CONTEXTS : "mandate_id, represented_workspace_id"
  MANDATE_VERSIONS o|--o{ ACTOR_CONTEXTS : "mandate_version_id, mandate_id"
```

### Campaigns
```mermaid
erDiagram
  ACTOR_CONTEXTS {
    uuid id "external entity; see other module"
  }
  BRAND_PROFILES {
    uuid id "external entity; see other module"
  }
  CAMPAIGN_APPLICATIONS {
    uuid id PK
    uuid campaign_id FK
    uuid creator_workspace_id FK
    uuid submitted_actor_id FK
    numeric proposed_fee
    text approach
    text portfolio_url
    boolean availability_confirmed
    text status
    timestamptz created_at
  }
  CAMPAIGN_ASSIGNMENTS {
    uuid campaign_id PK, FK
    uuid membership_id PK, FK
    uuid assigned_actor_id FK
    text responsibility PK
    text status
    timestamptz assigned_at
  }
  CAMPAIGN_INVITES {
    uuid campaign_id PK, FK
    uuid creator_workspace_id PK, FK
    text status
    uuid created_actor_id FK
    timestamptz created_at
  }
  CAMPAIGN_PLATFORMS {
    uuid campaign_id PK, FK
    text platform PK
  }
  CAMPAIGN_REQUIREMENTS {
    uuid id PK
    uuid campaign_id FK
    text title
    text description
    integer quantity
    date due_on
  }
  CAMPAIGNS {
    uuid id PK
    uuid brand_workspace_id FK
    uuid created_actor_id FK
    text title
    text objective
    text brief
    numeric budget
    char currency
    date starts_on
    date ends_on
    text status
    text visibility
    timestamptz created_at
  }
  CREATOR_PROFILES {
    uuid id "external entity; see other module"
  }
  MEMBERSHIPS {
    uuid id "external entity; see other module"
  }
  BRAND_PROFILES ||--o{ CAMPAIGNS : "brand_workspace_id"
  ACTOR_CONTEXTS ||--o{ CAMPAIGNS : "created_actor_id, brand_workspace_id"
  CAMPAIGNS ||--o{ CAMPAIGN_ASSIGNMENTS : "campaign_id"
  MEMBERSHIPS ||--o{ CAMPAIGN_ASSIGNMENTS : "membership_id"
  ACTOR_CONTEXTS ||--o{ CAMPAIGN_ASSIGNMENTS : "assigned_actor_id"
  CAMPAIGNS ||--o{ CAMPAIGN_PLATFORMS : "campaign_id"
  CAMPAIGNS ||--o{ CAMPAIGN_REQUIREMENTS : "campaign_id"
  CAMPAIGNS ||--o{ CAMPAIGN_INVITES : "campaign_id"
  CREATOR_PROFILES ||--o{ CAMPAIGN_INVITES : "creator_workspace_id"
  ACTOR_CONTEXTS ||--o{ CAMPAIGN_INVITES : "created_actor_id"
  CAMPAIGNS ||--o{ CAMPAIGN_APPLICATIONS : "campaign_id"
  CREATOR_PROFILES ||--o{ CAMPAIGN_APPLICATIONS : "creator_workspace_id"
  ACTOR_CONTEXTS ||--o{ CAMPAIGN_APPLICATIONS : "submitted_actor_id, creator_workspace_id"
```

### Negotiation
```mermaid
erDiagram
  ACTOR_CONTEXTS {
    uuid id "external entity; see other module"
  }
  BRAND_PROFILES {
    uuid id "external entity; see other module"
  }
  CAMPAIGN_APPLICATIONS {
    uuid id "external entity; see other module"
  }
  CAMPAIGNS {
    uuid id "external entity; see other module"
  }
  CREATOR_PROFILES {
    uuid id "external entity; see other module"
  }
  PROPOSAL_DECISIONS {
    uuid id PK
    uuid proposal_version_id FK
    uuid party_workspace_id FK
    uuid actor_id FK
    text kind
    text note
    timestamptz created_at
  }
  PROPOSAL_DELIVERABLES {
    uuid id PK
    uuid proposal_version_id FK
    text title
    text description
    integer quantity
    date due_on
  }
  PROPOSAL_VERSIONS {
    uuid id PK
    uuid proposal_id FK
    integer version_no
    uuid author_actor_id FK
    text title
    text objective
    text brief
    numeric total_fee
    char currency
    numeric deposit_pct
    date starts_on
    date ends_on
    text usage_rights
    integer revision_limit
    text exclusivity
    text note
    timestamptz expires_at
    timestamptz created_at
  }
  PROPOSALS {
    uuid id PK
    uuid brand_workspace_id FK
    uuid creator_workspace_id FK
    uuid campaign_id FK
    uuid application_id FK
    text kind
    text status
    uuid created_actor_id FK
    timestamptz created_at
  }
  WORKSPACES {
    uuid id "external entity; see other module"
  }
  BRAND_PROFILES ||--o{ PROPOSALS : "brand_workspace_id"
  CREATOR_PROFILES ||--o{ PROPOSALS : "creator_workspace_id"
  ACTOR_CONTEXTS ||--o{ PROPOSALS : "created_actor_id"
  CAMPAIGNS o|--o{ PROPOSALS : "campaign_id, brand_workspace_id"
  CAMPAIGN_APPLICATIONS o|--o{ PROPOSALS : "application_id, campaign_id, creator_workspace_id"
  PROPOSALS ||--o{ PROPOSAL_VERSIONS : "proposal_id"
  ACTOR_CONTEXTS ||--o{ PROPOSAL_VERSIONS : "author_actor_id"
  PROPOSAL_VERSIONS ||--o{ PROPOSAL_DELIVERABLES : "proposal_version_id"
  PROPOSAL_VERSIONS ||--o{ PROPOSAL_DECISIONS : "proposal_version_id"
  WORKSPACES ||--o{ PROPOSAL_DECISIONS : "party_workspace_id"
  ACTOR_CONTEXTS ||--o{ PROPOSAL_DECISIONS : "actor_id, party_workspace_id"
```

### Collaboration
```mermaid
erDiagram
  ACTOR_CONTEXTS {
    uuid id "external entity; see other module"
  }
  AGREEMENTS {
    uuid id PK
    uuid collaboration_id FK
    uuid proposal_id FK
    uuid proposal_version_id FK
    integer revision_no
    timestamptz accepted_at
  }
  AMENDMENT_REQUESTS {
    uuid proposal_id PK, FK
    uuid collaboration_id FK
    uuid brand_workspace_id FK
    uuid creator_workspace_id FK
  }
  BRAND_PROFILES {
    uuid id "external entity; see other module"
  }
  CANCELLATION_REQUESTS {
    uuid id PK
    uuid collaboration_id FK
    uuid requested_actor_id FK
    text reason
    text detail
    text status
    timestamptz created_at
  }
  COLLABORATION_FILES {
    uuid collaboration_id PK, FK
    uuid file_id PK, FK
    text category
    uuid shared_actor_id FK
    timestamptz shared_at
  }
  COLLABORATIONS {
    uuid id PK
    uuid brand_workspace_id FK
    uuid creator_workspace_id FK
    uuid initial_proposal_id FK
    text status
    timestamptz created_at
    timestamptz completed_at
  }
  COMPLETION_DECISIONS {
    uuid collaboration_id PK, FK
    uuid party_workspace_id PK, FK
    uuid actor_id FK
    timestamptz confirmed_at
  }
  CONTENT_REVIEWS {
    uuid id PK
    uuid submission_id FK
    uuid reviewed_actor_id FK
    text decision
    text feedback
    timestamptz created_at
  }
  CREATOR_PROFILES {
    uuid id "external entity; see other module"
  }
  DELIVERABLE_ASSIGNMENTS {
    uuid deliverable_id PK, FK
    uuid membership_id PK, FK
    uuid assigned_actor_id FK
    timestamptz assigned_at
    text status
  }
  DELIVERABLES {
    uuid id PK
    uuid collaboration_id FK
    uuid agreement_id FK
    uuid source_spec_id FK
    uuid created_actor_id FK
    text title
    text description
    date due_on
    integer quantity
    text status
    timestamptz created_at
  }
  FILES {
    uuid id PK
    uuid owner_workspace_id FK
    uuid uploaded_actor_id FK
    text storage_key
    text external_url
    text filename
    text mime_type
    bigint size_bytes
    text scan_status
    timestamptz created_at
  }
  MEMBERSHIPS {
    uuid id "external entity; see other module"
  }
  PERFORMANCE_REPORTS {
    uuid id PK
    uuid collaboration_id FK
    uuid reported_actor_id FK
    integer version_no
    bigint views
    numeric engagement_pct
    bigint clicks
    text source_url
    text note
    timestamptz measured_at
    timestamptz created_at
  }
  PROPOSAL_DELIVERABLES {
    uuid id "external entity; see other module"
  }
  PROPOSAL_VERSIONS {
    uuid id "external entity; see other module"
  }
  PROPOSALS {
    uuid id "external entity; see other module"
  }
  PUBLICATIONS {
    uuid id PK
    uuid submission_id FK
    uuid actor_id FK
    text platform
    text url
    timestamptz published_at
    timestamptz created_at
  }
  REVIEWS {
    uuid id PK
    uuid collaboration_id FK
    uuid reviewer_workspace_id FK
    uuid reviewee_workspace_id FK
    uuid actor_id FK
    smallint rating
    text body
    text status
    timestamptz created_at
  }
  SUBMISSION_FILES {
    uuid submission_id PK, FK
    uuid file_id PK, FK
  }
  SUBMISSIONS {
    uuid id PK
    uuid deliverable_id FK
    integer version_no
    uuid submitted_actor_id FK
    text note
    timestamptz created_at
  }
  WORKSPACES {
    uuid id "external entity; see other module"
  }
  BRAND_PROFILES ||--o{ COLLABORATIONS : "brand_workspace_id"
  CREATOR_PROFILES ||--o{ COLLABORATIONS : "creator_workspace_id"
  PROPOSALS ||--o{ COLLABORATIONS : "initial_proposal_id, brand_workspace_id, creator_workspace_id"
  PROPOSALS ||--o{ AMENDMENT_REQUESTS : "proposal_id, brand_workspace_id, creator_workspace_id"
  COLLABORATIONS ||--o{ AMENDMENT_REQUESTS : "collaboration_id, brand_workspace_id, creator_workspace_id"
  COLLABORATIONS ||--o{ AGREEMENTS : "collaboration_id"
  PROPOSAL_VERSIONS ||--o{ AGREEMENTS : "proposal_version_id, proposal_id"
  COLLABORATIONS ||--o{ DELIVERABLES : "collaboration_id"
  PROPOSAL_DELIVERABLES o|--o{ DELIVERABLES : "source_spec_id"
  ACTOR_CONTEXTS ||--o{ DELIVERABLES : "created_actor_id"
  AGREEMENTS ||--o{ DELIVERABLES : "agreement_id, collaboration_id"
  DELIVERABLES ||--o{ DELIVERABLE_ASSIGNMENTS : "deliverable_id"
  MEMBERSHIPS ||--o{ DELIVERABLE_ASSIGNMENTS : "membership_id"
  ACTOR_CONTEXTS ||--o{ DELIVERABLE_ASSIGNMENTS : "assigned_actor_id"
  WORKSPACES ||--o{ FILES : "owner_workspace_id"
  ACTOR_CONTEXTS ||--o{ FILES : "uploaded_actor_id, owner_workspace_id"
  COLLABORATIONS ||--o{ COLLABORATION_FILES : "collaboration_id"
  FILES ||--o{ COLLABORATION_FILES : "file_id"
  ACTOR_CONTEXTS ||--o{ COLLABORATION_FILES : "shared_actor_id"
  DELIVERABLES ||--o{ SUBMISSIONS : "deliverable_id"
  ACTOR_CONTEXTS ||--o{ SUBMISSIONS : "submitted_actor_id"
  SUBMISSIONS ||--o{ SUBMISSION_FILES : "submission_id"
  FILES ||--o{ SUBMISSION_FILES : "file_id"
  SUBMISSIONS ||--o| CONTENT_REVIEWS : "submission_id"
  ACTOR_CONTEXTS ||--o{ CONTENT_REVIEWS : "reviewed_actor_id"
  SUBMISSIONS ||--o{ PUBLICATIONS : "submission_id"
  ACTOR_CONTEXTS ||--o{ PUBLICATIONS : "actor_id"
  COLLABORATIONS ||--o{ PERFORMANCE_REPORTS : "collaboration_id"
  ACTOR_CONTEXTS ||--o{ PERFORMANCE_REPORTS : "reported_actor_id"
  COLLABORATIONS ||--o{ COMPLETION_DECISIONS : "collaboration_id"
  WORKSPACES ||--o{ COMPLETION_DECISIONS : "party_workspace_id"
  ACTOR_CONTEXTS ||--o{ COMPLETION_DECISIONS : "actor_id, party_workspace_id"
  COLLABORATIONS ||--o{ CANCELLATION_REQUESTS : "collaboration_id"
  ACTOR_CONTEXTS ||--o{ CANCELLATION_REQUESTS : "requested_actor_id"
  COLLABORATIONS ||--o{ REVIEWS : "collaboration_id"
  WORKSPACES ||--o{ REVIEWS : "reviewer_workspace_id"
  WORKSPACES ||--o{ REVIEWS : "reviewee_workspace_id"
  ACTOR_CONTEXTS ||--o{ REVIEWS : "actor_id, reviewer_workspace_id"
```

### Communication
```mermaid
erDiagram
  ACTOR_CONTEXTS {
    uuid id "external entity; see other module"
  }
  CALENDAR_EVENTS {
    uuid id PK
    uuid owner_workspace_id FK
    uuid created_actor_id FK
    uuid collaboration_id FK
    uuid campaign_id FK
    text kind
    text title
    text agenda
    text meeting_url
    timestamptz starts_at
    timestamptz ends_at
    text timezone
    text status
    integer version_no
    timestamptz created_at
  }
  CAMPAIGNS {
    uuid id "external entity; see other module"
  }
  COLLABORATIONS {
    uuid id "external entity; see other module"
  }
  CONVERSATION_PARTICIPANTS {
    uuid conversation_id PK, FK
    uuid workspace_id PK, FK
    timestamptz joined_at
    timestamptz left_at
  }
  CONVERSATION_READ_STATES {
    uuid conversation_id PK, FK
    uuid membership_id PK, FK
    timestamptz last_read_at
  }
  CONVERSATIONS {
    uuid id PK
    uuid collaboration_id FK
    uuid proposal_id FK
    uuid created_actor_id FK
    text subject
    timestamptz created_at
  }
  EVENT_PARTICIPANTS {
    uuid event_id PK, FK
    uuid workspace_id PK, FK
    integer event_version PK
    text status
    uuid responded_actor_id FK
    timestamptz responded_at
  }
  FILES {
    uuid id "external entity; see other module"
  }
  MEMBERSHIPS {
    uuid id "external entity; see other module"
  }
  MESSAGE_ATTACHMENTS {
    uuid message_id PK, FK
    uuid file_id PK, FK
  }
  MESSAGES {
    uuid id PK
    uuid conversation_id FK
    uuid sender_workspace_id FK
    uuid sender_actor_id FK
    text body
    timestamptz created_at
  }
  PROPOSALS {
    uuid id "external entity; see other module"
  }
  WORKSPACE_AVAILABILITY {
    uuid id PK
    uuid workspace_id FK
    smallint weekday
    time start_time
    time end_time
    text timezone
  }
  WORKSPACES {
    uuid id "external entity; see other module"
  }
  COLLABORATIONS o|--o{ CONVERSATIONS : "collaboration_id"
  PROPOSALS o|--o{ CONVERSATIONS : "proposal_id"
  ACTOR_CONTEXTS ||--o{ CONVERSATIONS : "created_actor_id"
  CONVERSATIONS ||--o{ CONVERSATION_PARTICIPANTS : "conversation_id"
  WORKSPACES ||--o{ CONVERSATION_PARTICIPANTS : "workspace_id"
  CONVERSATION_PARTICIPANTS ||--o{ MESSAGES : "conversation_id, sender_workspace_id"
  ACTOR_CONTEXTS ||--o{ MESSAGES : "sender_actor_id, sender_workspace_id"
  MESSAGES ||--o{ MESSAGE_ATTACHMENTS : "message_id"
  FILES ||--o{ MESSAGE_ATTACHMENTS : "file_id"
  CONVERSATIONS ||--o{ CONVERSATION_READ_STATES : "conversation_id"
  MEMBERSHIPS ||--o{ CONVERSATION_READ_STATES : "membership_id"
  WORKSPACES ||--o{ CALENDAR_EVENTS : "owner_workspace_id"
  COLLABORATIONS o|--o{ CALENDAR_EVENTS : "collaboration_id"
  CAMPAIGNS o|--o{ CALENDAR_EVENTS : "campaign_id"
  ACTOR_CONTEXTS ||--o{ CALENDAR_EVENTS : "created_actor_id, owner_workspace_id"
  CALENDAR_EVENTS ||--o{ EVENT_PARTICIPANTS : "event_id"
  WORKSPACES ||--o{ EVENT_PARTICIPANTS : "workspace_id"
  ACTOR_CONTEXTS o|--o{ EVENT_PARTICIPANTS : "responded_actor_id"
  WORKSPACES ||--o{ WORKSPACE_AVAILABILITY : "workspace_id"
```

### Finance
```mermaid
erDiagram
  ACTOR_CONTEXTS {
    uuid id "external entity; see other module"
  }
  AGENCY_MANDATES {
    uuid id "external entity; see other module"
  }
  AGREEMENTS {
    uuid id "external entity; see other module"
  }
  CLIENT_BUDGET_RECORDS {
    uuid id PK
    uuid mandate_id FK
    date period_start
    date period_end
    numeric amount
    char currency
    uuid created_actor_id FK
  }
  COLLABORATIONS {
    uuid id "external entity; see other module"
  }
  FILES {
    uuid id "external entity; see other module"
  }
  INVOICE_RECORDS {
    uuid id PK
    uuid obligation_id FK
    text reference
    text kind
    uuid file_id FK
    timestamptz created_at
  }
  PAYMENT_OBLIGATIONS {
    uuid id PK
    text kind
    uuid collaboration_id FK
    uuid agreement_id FK
    uuid mandate_id FK
    uuid payer_workspace_id FK
    uuid payee_workspace_id FK
    text label
    numeric amount
    char currency
    date due_on
    text status
    timestamptz created_at
  }
  PAYMENT_REPORTS {
    uuid id PK
    uuid obligation_id FK
    uuid reported_actor_id FK
    text method
    text reference
    uuid proof_file_id FK
    timestamptz reported_at
    uuid confirmed_actor_id FK
    timestamptz resolved_at
    text status
  }
  WORKSPACES {
    uuid id "external entity; see other module"
  }
  COLLABORATIONS o|--o{ PAYMENT_OBLIGATIONS : "collaboration_id"
  AGENCY_MANDATES o|--o{ PAYMENT_OBLIGATIONS : "mandate_id"
  WORKSPACES ||--o{ PAYMENT_OBLIGATIONS : "payer_workspace_id"
  WORKSPACES ||--o{ PAYMENT_OBLIGATIONS : "payee_workspace_id"
  AGREEMENTS o|--o{ PAYMENT_OBLIGATIONS : "agreement_id, collaboration_id"
  PAYMENT_OBLIGATIONS ||--o{ PAYMENT_REPORTS : "obligation_id"
  ACTOR_CONTEXTS ||--o{ PAYMENT_REPORTS : "reported_actor_id"
  FILES o|--o{ PAYMENT_REPORTS : "proof_file_id"
  ACTOR_CONTEXTS o|--o{ PAYMENT_REPORTS : "confirmed_actor_id"
  PAYMENT_OBLIGATIONS ||--o{ INVOICE_RECORDS : "obligation_id"
  FILES o|--o{ INVOICE_RECORDS : "file_id"
  AGENCY_MANDATES ||--o{ CLIENT_BUDGET_RECORDS : "mandate_id"
  ACTOR_CONTEXTS ||--o{ CLIENT_BUDGET_RECORDS : "created_actor_id"
```

### Governance
```mermaid
erDiagram
  ACTIVITY_LOGS {
    uuid id PK
    uuid actor_user_id FK
    uuid actor_context_id FK
    uuid resource_workspace_id FK
    text action
    text resource_type
    uuid resource_id
    jsonb previous_values
    jsonb new_values
    timestamptz created_at
  }
  ACTOR_CONTEXTS {
    uuid id "external entity; see other module"
  }
  CANCELLATION_REQUESTS {
    uuid id "external entity; see other module"
  }
  COLLABORATIONS {
    uuid id "external entity; see other module"
  }
  FILES {
    uuid id "external entity; see other module"
  }
  MODERATION_CASES {
    uuid id PK
    text kind
    uuid subject_workspace_id FK
    uuid subject_user_id FK
    uuid collaboration_id FK
    uuid cancellation_request_id FK
    uuid reported_by_user_id FK
    uuid reported_actor_id FK
    text detail
    text status
    timestamptz created_at
  }
  MODERATION_DECISIONS {
    uuid id PK
    uuid case_id FK
    uuid admin_user_id FK
    text decision
    text note
    timestamptz created_at
  }
  MODERATION_EVIDENCE {
    uuid case_id PK, FK
    uuid file_id PK, FK
  }
  NOTIFICATIONS {
    uuid id PK
    uuid recipient_user_id FK
    uuid workspace_id FK
    text kind
    text resource_type
    uuid resource_id
    text message
    timestamptz read_at
    timestamptz created_at
  }
  PLATFORM_ADMINS {
    uuid id "external entity; see other module"
  }
  USERS {
    uuid id "external entity; see other module"
  }
  WORKSPACES {
    uuid id "external entity; see other module"
  }
  USERS ||--o{ NOTIFICATIONS : "recipient_user_id"
  WORKSPACES o|--o{ NOTIFICATIONS : "workspace_id"
  WORKSPACES o|--o{ MODERATION_CASES : "subject_workspace_id"
  USERS o|--o{ MODERATION_CASES : "subject_user_id"
  COLLABORATIONS o|--o{ MODERATION_CASES : "collaboration_id"
  CANCELLATION_REQUESTS o|--o{ MODERATION_CASES : "cancellation_request_id"
  USERS ||--o{ MODERATION_CASES : "reported_by_user_id"
  ACTOR_CONTEXTS o|--o{ MODERATION_CASES : "reported_actor_id"
  MODERATION_CASES ||--o{ MODERATION_EVIDENCE : "case_id"
  FILES ||--o{ MODERATION_EVIDENCE : "file_id"
  MODERATION_CASES ||--o{ MODERATION_DECISIONS : "case_id"
  PLATFORM_ADMINS ||--o{ MODERATION_DECISIONS : "admin_user_id"
  USERS ||--o{ ACTIVITY_LOGS : "actor_user_id"
  ACTOR_CONTEXTS o|--o{ ACTIVITY_LOGS : "actor_context_id"
  WORKSPACES o|--o{ ACTIVITY_LOGS : "resource_workspace_id"
```

### Subscriptions
```mermaid
erDiagram
  PLAN_ENTITLEMENTS {
    uuid plan_id PK, FK
    text feature_code PK
    boolean enabled
    integer limit_value
  }
  PLANS {
    uuid id PK
    text workspace_type
    text code
    integer version_no
    text name
    numeric monthly_price
    numeric annual_price
    char currency
    boolean is_published
  }
  SUBSCRIPTIONS {
    uuid id PK
    uuid workspace_id FK
    text workspace_type FK
    uuid plan_id FK
    text billing_cycle
    text status
    timestamptz starts_at
    timestamptz ends_at
    timestamptz created_at
  }
  WORKSPACES {
    uuid id "external entity; see other module"
  }
  PLANS ||--o{ PLAN_ENTITLEMENTS : "plan_id"
  WORKSPACES ||--o{ SUBSCRIPTIONS : "workspace_id, workspace_type"
  PLANS ||--o{ SUBSCRIPTIONS : "plan_id, workspace_type"
```
