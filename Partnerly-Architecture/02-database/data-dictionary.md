# Physical data dictionary
Generated from 001_schema.sql. Types, checks and FK declarations below are authoritative. Junction tables use composite keys where appropriate.

## Identity

### `users`
Personal identity; credentials are not organization credentials.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
email text NOT NULL CHECK (length(trim(email)) > 3),
first_name text NOT NULL,
last_name text NOT NULL,
avatar_url text,
phone text,
email_verified_at timestamptz,
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','active','suspended','closed')),
created_at timestamptz NOT NULL DEFAULT now(),
updated_at timestamptz NOT NULL DEFAULT now()
```

### `auth_identities`
External or internal authentication identity. Store hashes only for local password provider.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
user_id uuid NOT NULL REFERENCES users(id),
provider text NOT NULL,
provider_subject text NOT NULL,
password_hash text,
CHECK ((provider = 'password' AND password_hash IS NOT NULL) OR (provider <> 'password' AND password_hash IS NULL)),
UNIQUE (provider,provider_subject),
UNIQUE (user_id,provider),
created_at timestamptz NOT NULL DEFAULT now()
```

### `auth_tokens`
Hashed single-use email verification and password recovery tokens.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
user_id uuid NOT NULL REFERENCES users(id),
purpose text NOT NULL CHECK (purpose IN ('verify_email','reset_password')),
token_hash text NOT NULL UNIQUE,
expires_at timestamptz NOT NULL,
consumed_at timestamptz,
created_at timestamptz NOT NULL DEFAULT now(),
CHECK (expires_at > created_at)
```

### `sessions`
Revocable refresh-token sessions if authentication is self-managed.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
user_id uuid NOT NULL REFERENCES users(id),
refresh_token_hash text NOT NULL UNIQUE,
expires_at timestamptz NOT NULL,
revoked_at timestamptz,
created_at timestamptz NOT NULL DEFAULT now(),
CHECK (expires_at > created_at)
```

### `workspaces`
Professional entity; ownership and resource scope are independent of personal login.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
type text NOT NULL CHECK (type IN ('brand','creator','agency')),
name text NOT NULL,
slug text NOT NULL UNIQUE,
logo_url text,
cover_url text,
bio text,
city text,
country_code char(2) NOT NULL DEFAULT 'TN',
website_url text,
visibility text NOT NULL DEFAULT 'public' CHECK (visibility IN ('public','private')),
discoverable boolean NOT NULL DEFAULT true,
status text NOT NULL DEFAULT 'active' CHECK (status IN ('active','suspended','archived')),
verification_status text NOT NULL DEFAULT 'unverified' CHECK (verification_status IN ('unverified','pending','verified','rejected')),
created_by uuid NOT NULL REFERENCES users(id),
created_at timestamptz NOT NULL DEFAULT now(),
updated_at timestamptz NOT NULL DEFAULT now(),
UNIQUE (id,type)
```

### `roles`
Predefined workspace roles, scoped by workspace type.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
workspace_type text NOT NULL CHECK (workspace_type IN ('brand','creator','agency')),
code text NOT NULL,
name text NOT NULL,
UNIQUE (workspace_type,code),
UNIQUE (id,workspace_type)
```

### `permissions`
Stable action-level permission vocabulary.
```sql
code text PRIMARY KEY,
description text NOT NULL
```

### `role_permissions`
Role grants.
```sql
role_id uuid NOT NULL REFERENCES roles(id),
permission_code text NOT NULL REFERENCES permissions(code),
PRIMARY KEY (role_id,permission_code)
```

### `memberships`
Many-to-many users/workspaces; one role per membership in MVP.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
user_id uuid NOT NULL REFERENCES users(id),
workspace_id uuid NOT NULL,
workspace_type text NOT NULL,
role_id uuid NOT NULL,
status text NOT NULL DEFAULT 'active' CHECK (status IN ('active','suspended','revoked')),
invited_by uuid REFERENCES users(id),
joined_at timestamptz NOT NULL DEFAULT now(),
revoked_at timestamptz,
FOREIGN KEY (workspace_id,workspace_type) REFERENCES workspaces(id,type),
FOREIGN KEY (role_id,workspace_type) REFERENCES roles(id,workspace_type),
UNIQUE (user_id,workspace_id),
UNIQUE (id,workspace_id)
```

### `invitations`
Email-bound, expiring, one-time organization invitation.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
workspace_id uuid NOT NULL,
workspace_type text NOT NULL,
role_id uuid NOT NULL,
email text NOT NULL,
invited_by_membership_id uuid NOT NULL,
accepted_by uuid REFERENCES users(id),
token_hash text NOT NULL UNIQUE,
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','accepted','declined','expired','revoked')),
expires_at timestamptz NOT NULL,
accepted_at timestamptz,
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (workspace_id,workspace_type) REFERENCES workspaces(id,type),
FOREIGN KEY (role_id,workspace_type) REFERENCES roles(id,workspace_type),
FOREIGN KEY (invited_by_membership_id,workspace_id) REFERENCES memberships(id,workspace_id),
CHECK (expires_at > created_at),
CHECK (status <> 'accepted' OR (accepted_by IS NOT NULL AND accepted_at IS NOT NULL))
```

### `user_preferences`
Personal preferences, not organization preferences.
```sql
user_id uuid PRIMARY KEY REFERENCES users(id),
locale text NOT NULL DEFAULT 'en',
timezone text NOT NULL DEFAULT 'Africa/Tunis',
email_notifications boolean NOT NULL DEFAULT true,
last_workspace_id uuid REFERENCES workspaces(id)
```

### `terms_acceptances`
Records explicit acceptance of terms/privacy versions on signup.
```sql
user_id uuid NOT NULL REFERENCES users(id),
document_type text NOT NULL CHECK (document_type IN ('terms','privacy')),
document_version text NOT NULL,
accepted_at timestamptz NOT NULL DEFAULT now(),
PRIMARY KEY (user_id,document_type,document_version)
```

### `platform_admins`
Explicit platform-level privilege; never granted via public registration.
```sql
user_id uuid PRIMARY KEY REFERENCES users(id),
role text NOT NULL CHECK (role IN ('admin','moderator')),
granted_by uuid REFERENCES users(id),
active boolean NOT NULL DEFAULT true,
granted_at timestamptz NOT NULL DEFAULT now()
```

## Profiles

### `brand_profiles`
Brand subtype; exactly one corresponding subtype is created in onboarding transaction.
```sql
workspace_id uuid PRIMARY KEY,
workspace_type text NOT NULL DEFAULT 'brand' CHECK (workspace_type = 'brand'),
industry text,
contact_name text,
registration_number text,
business_address text,
contact_email text,
target_audience text,
FOREIGN KEY (workspace_id,workspace_type) REFERENCES workspaces(id,type)
```

### `creator_profiles`
Creator subtype; exactly one corresponding subtype is created in onboarding transaction.
```sql
workspace_id uuid PRIMARY KEY,
workspace_type text NOT NULL DEFAULT 'creator' CHECK (workspace_type = 'creator'),
starting_rate numeric(14,3) CHECK (starting_rate >= 0),
availability text NOT NULL DEFAULT 'available' CHECK (availability IN ('available','limited','unavailable')),
show_rates boolean NOT NULL DEFAULT true,
portfolio_url text,
FOREIGN KEY (workspace_id,workspace_type) REFERENCES workspaces(id,type)
```

### `agency_profiles`
Agency subtype; exactly one corresponding subtype is created in onboarding transaction.
```sql
workspace_id uuid PRIMARY KEY,
workspace_type text NOT NULL DEFAULT 'agency' CHECK (workspace_type = 'agency'),
agency_type text NOT NULL CHECK (agency_type IN ('brand','creator','both')),
registration_number text,
business_address text,
contact_email text,
phone text,
FOREIGN KEY (workspace_id,workspace_type) REFERENCES workspaces(id,type)
```

### `categories`
Directory taxonomy.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
name text NOT NULL UNIQUE,
slug text NOT NULL UNIQUE
```

### `workspace_categories`
Many-to-many category tagging.
```sql
workspace_id uuid NOT NULL REFERENCES workspaces(id),
category_id uuid NOT NULL REFERENCES categories(id),
PRIMARY KEY (workspace_id,category_id)
```

### `workspace_languages`
Professional languages.
```sql
workspace_id uuid NOT NULL REFERENCES workspaces(id),
language_code text NOT NULL,
PRIMARY KEY (workspace_id,language_code)
```

### `social_accounts`
Manually provided social profile links; no OAuth/social ingestion in MVP.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
workspace_id uuid NOT NULL REFERENCES workspaces(id),
platform text NOT NULL,
handle text NOT NULL,
url text NOT NULL,
UNIQUE (workspace_id,platform,handle),
created_at timestamptz NOT NULL DEFAULT now()
```

### `audience_snapshots`
Self-reported audience numbers, demographics and source date.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
social_account_id uuid NOT NULL REFERENCES social_accounts(id),
followers bigint CHECK (followers >= 0),
engagement_pct numeric(7,3) CHECK (engagement_pct BETWEEN 0 AND 100),
demographics jsonb NOT NULL DEFAULT '{}'::jsonb,
source text NOT NULL DEFAULT 'self_reported' CHECK (source = 'self_reported'),
measured_at timestamptz NOT NULL,
created_at timestamptz NOT NULL DEFAULT now()
```

### `portfolio_items`
Creator or organization selected work.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
workspace_id uuid NOT NULL REFERENCES workspaces(id),
title text NOT NULL,
description text,
media_url text,
external_url text,
sort_order integer NOT NULL DEFAULT 0,
is_public boolean NOT NULL DEFAULT true,
created_at timestamptz NOT NULL DEFAULT now()
```

### `rate_cards`
Indicative creator service prices, not binding proposals.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
service text NOT NULL,
amount numeric(14,3) NOT NULL CHECK (amount >= 0),
currency char(3) NOT NULL DEFAULT 'TND' CHECK (currency = 'TND'),
active boolean NOT NULL DEFAULT true,
created_at timestamptz NOT NULL DEFAULT now()
```

### `saved_profiles`
Organization-wide shortlist, with individual actor attribution.
```sql
workspace_id uuid NOT NULL REFERENCES workspaces(id),
saved_workspace_id uuid NOT NULL REFERENCES workspaces(id),
saved_by_membership_id uuid NOT NULL,
saved_at timestamptz NOT NULL DEFAULT now(),
PRIMARY KEY (workspace_id,saved_workspace_id),
FOREIGN KEY (saved_by_membership_id,workspace_id) REFERENCES memberships(id,workspace_id),
CHECK (workspace_id <> saved_workspace_id)
```

## Agency

### `agency_mandates`
Delegated relationship, never ownership or direct membership of client.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
agency_workspace_id uuid NOT NULL REFERENCES agency_profiles(workspace_id),
represented_workspace_id uuid NOT NULL REFERENCES workspaces(id),
represented_type text NOT NULL CHECK (represented_type IN ('brand','creator')),
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','active','declined','revoked','expired')),
created_by_membership_id uuid NOT NULL,
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (represented_workspace_id,represented_type) REFERENCES workspaces(id,type),
FOREIGN KEY (created_by_membership_id,agency_workspace_id) REFERENCES memberships(id,workspace_id),
UNIQUE (id,agency_workspace_id),
UNIQUE (id,represented_workspace_id),
CHECK (agency_workspace_id <> represented_workspace_id)
```

### `mandate_versions`
Versioned delegated permissions and commercial terms; active version chosen only on client acceptance.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
mandate_id uuid NOT NULL REFERENCES agency_mandates(id),
version_no integer NOT NULL CHECK (version_no > 0),
requires_approval boolean NOT NULL DEFAULT true,
commission_pct numeric(5,2) CHECK (commission_pct BETWEEN 0 AND 100),
service_fee numeric(14,3) CHECK (service_fee >= 0),
starts_at timestamptz NOT NULL,
ends_at timestamptz,
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','accepted','declined','superseded')),
proposed_by_membership_id uuid NOT NULL REFERENCES memberships(id),
accepted_by_membership_id uuid REFERENCES memberships(id),
accepted_at timestamptz,
created_at timestamptz NOT NULL DEFAULT now(),
CHECK (ends_at IS NULL OR ends_at > starts_at),
CHECK (status <> 'accepted' OR (accepted_by_membership_id IS NOT NULL AND accepted_at IS NOT NULL)),
UNIQUE (mandate_id,version_no),
UNIQUE (id,mandate_id)
```

### `mandate_permissions`
Permissions for a specific mandate version, not the entire client account.
```sql
mandate_version_id uuid NOT NULL REFERENCES mandate_versions(id),
permission_code text NOT NULL REFERENCES permissions(code),
PRIMARY KEY (mandate_version_id,permission_code)
```

### `client_assignments`
Employee-to-mandate assignment, composite FKs guarantee same agency.
```sql
membership_id uuid NOT NULL,
mandate_id uuid NOT NULL,
agency_workspace_id uuid NOT NULL,
assigned_by_membership_id uuid NOT NULL,
status text NOT NULL DEFAULT 'active' CHECK (status IN ('active','revoked')),
assigned_at timestamptz NOT NULL DEFAULT now(),
PRIMARY KEY (membership_id,mandate_id),
FOREIGN KEY (membership_id,agency_workspace_id) REFERENCES memberships(id,workspace_id),
FOREIGN KEY (mandate_id,agency_workspace_id) REFERENCES agency_mandates(id,agency_workspace_id),
FOREIGN KEY (assigned_by_membership_id,agency_workspace_id) REFERENCES memberships(id,workspace_id)
```

### `invitation_mandates`
Proposed agency client assignments included in employee invitation, activated only after acceptance.
```sql
invitation_id uuid NOT NULL REFERENCES invitations(id),
mandate_id uuid NOT NULL REFERENCES agency_mandates(id),
PRIMARY KEY (invitation_id,mandate_id)
```

### `creator_network`
Agency shortlist of creators, without representation rights.
```sql
agency_workspace_id uuid NOT NULL REFERENCES agency_profiles(workspace_id),
creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
added_by_membership_id uuid NOT NULL,
created_at timestamptz NOT NULL DEFAULT now(),
PRIMARY KEY (agency_workspace_id,creator_workspace_id),
FOREIGN KEY (added_by_membership_id,agency_workspace_id) REFERENCES memberships(id,workspace_id)
```

### `actor_contexts`
Immutable attribution for business mutations; direct actor or agency acting for a represented workspace.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
membership_id uuid NOT NULL,
acting_workspace_id uuid NOT NULL,
represented_workspace_id uuid NOT NULL REFERENCES workspaces(id),
mandate_id uuid,
mandate_version_id uuid,
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (membership_id,acting_workspace_id) REFERENCES memberships(id,workspace_id),
FOREIGN KEY (mandate_id,acting_workspace_id) REFERENCES agency_mandates(id,agency_workspace_id),
FOREIGN KEY (mandate_id,represented_workspace_id) REFERENCES agency_mandates(id,represented_workspace_id),
FOREIGN KEY (mandate_version_id,mandate_id) REFERENCES mandate_versions(id,mandate_id),
CHECK ((mandate_id IS NULL AND mandate_version_id IS NULL AND acting_workspace_id = represented_workspace_id) OR (mandate_id IS NOT NULL AND mandate_version_id IS NOT NULL AND acting_workspace_id <> represented_workspace_id)),
UNIQUE (id,represented_workspace_id)
```

## Campaigns

### `campaigns`
Brand-owned campaign, optionally created by authorized agency.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
brand_workspace_id uuid NOT NULL REFERENCES brand_profiles(workspace_id),
created_actor_id uuid NOT NULL,
title text NOT NULL,
objective text NOT NULL,
brief text NOT NULL,
budget numeric(14,3) NOT NULL CHECK (budget >= 0),
currency char(3) NOT NULL DEFAULT 'TND' CHECK (currency = 'TND'),
starts_on date NOT NULL,
ends_on date NOT NULL,
status text NOT NULL DEFAULT 'draft' CHECK (status IN ('draft','open','closed','cancelled')),
visibility text NOT NULL DEFAULT 'public' CHECK (visibility IN ('public','private')),
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (created_actor_id,brand_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id),
CHECK (ends_on >= starts_on),
UNIQUE (id,brand_workspace_id)
```

### `campaign_assignments`
Campaign responsibilities for authorized organization employees, including agency staff.
```sql
campaign_id uuid NOT NULL REFERENCES campaigns(id),
membership_id uuid NOT NULL REFERENCES memberships(id),
assigned_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
responsibility text NOT NULL,
status text NOT NULL DEFAULT 'active' CHECK (status IN ('active','revoked')),
assigned_at timestamptz NOT NULL DEFAULT now(),
PRIMARY KEY (campaign_id,membership_id,responsibility)
```

### `campaign_platforms`
Platforms requested by campaign.
```sql
campaign_id uuid NOT NULL REFERENCES campaigns(id),
platform text NOT NULL,
PRIMARY KEY (campaign_id,platform)
```

### `campaign_requirements`
Expected deliverables and criteria.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
campaign_id uuid NOT NULL REFERENCES campaigns(id),
title text NOT NULL,
description text,
quantity integer NOT NULL DEFAULT 1 CHECK (quantity > 0),
due_on date
```

### `campaign_invites`
Private campaign invitation to a specific creator.
```sql
campaign_id uuid NOT NULL REFERENCES campaigns(id),
creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','accepted','declined','revoked')),
created_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
created_at timestamptz NOT NULL DEFAULT now(),
PRIMARY KEY (campaign_id,creator_workspace_id)
```

### `campaign_applications`
One creator application per campaign.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
campaign_id uuid NOT NULL REFERENCES campaigns(id),
creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
submitted_actor_id uuid NOT NULL,
proposed_fee numeric(14,3) NOT NULL CHECK (proposed_fee >= 0),
approach text NOT NULL,
portfolio_url text,
availability_confirmed boolean NOT NULL DEFAULT false,
status text NOT NULL DEFAULT 'new' CHECK (status IN ('new','shortlisted','declined','withdrawn','offer_sent','accepted')),
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (submitted_actor_id,creator_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id),
UNIQUE (campaign_id,creator_workspace_id),
UNIQUE (id,campaign_id,creator_workspace_id)
```

## Negotiation

### `proposals`
One negotiation thread between one brand and one creator; optional campaign/application.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
brand_workspace_id uuid NOT NULL REFERENCES brand_profiles(workspace_id),
creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
campaign_id uuid,
application_id uuid,
kind text NOT NULL DEFAULT 'initial' CHECK (kind IN ('initial','amendment')),
status text NOT NULL DEFAULT 'draft' CHECK (status IN ('draft','client_approval','sent','counteroffer','accepted','declined','withdrawn','expired')),
created_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (campaign_id,brand_workspace_id) REFERENCES campaigns(id,brand_workspace_id),
FOREIGN KEY (application_id,campaign_id,creator_workspace_id) REFERENCES campaign_applications(id,campaign_id,creator_workspace_id),
CHECK (application_id IS NULL OR campaign_id IS NOT NULL),
UNIQUE (id,brand_workspace_id,creator_workspace_id)
```

### `proposal_versions`
Append-only offer terms, each counteroffer is a new version.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
proposal_id uuid NOT NULL REFERENCES proposals(id),
version_no integer NOT NULL CHECK (version_no > 0),
author_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
title text NOT NULL,
objective text NOT NULL,
brief text,
total_fee numeric(14,3) NOT NULL CHECK (total_fee >= 0),
currency char(3) NOT NULL DEFAULT 'TND' CHECK (currency = 'TND'),
deposit_pct numeric(5,2) NOT NULL CHECK (deposit_pct BETWEEN 0 AND 100),
starts_on date NOT NULL,
ends_on date NOT NULL,
usage_rights text NOT NULL,
revision_limit integer NOT NULL CHECK (revision_limit >= 0),
exclusivity text NOT NULL DEFAULT 'none',
note text,
expires_at timestamptz,
created_at timestamptz NOT NULL DEFAULT now(),
CHECK (ends_on >= starts_on),
UNIQUE (proposal_id,version_no),
UNIQUE (id,proposal_id)
```

### `proposal_deliverables`
Immutable deliverable specifications for an offer version.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
proposal_version_id uuid NOT NULL REFERENCES proposal_versions(id),
title text NOT NULL,
description text,
quantity integer NOT NULL DEFAULT 1 CHECK (quantity > 0),
due_on date NOT NULL,
UNIQUE (id,proposal_version_id)
```

### `proposal_decisions`
Separate represented-party approval to send and acceptance of exact version.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
proposal_version_id uuid NOT NULL REFERENCES proposal_versions(id),
party_workspace_id uuid NOT NULL REFERENCES workspaces(id),
actor_id uuid NOT NULL,
kind text NOT NULL CHECK (kind IN ('authorize_send','accept','decline','withdraw')),
note text,
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (actor_id,party_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id),
UNIQUE (proposal_version_id,party_workspace_id,kind)
```

## Collaboration

### `collaborations`
Shared private partnership between a brand and a creator.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
brand_workspace_id uuid NOT NULL REFERENCES brand_profiles(workspace_id),
creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
initial_proposal_id uuid NOT NULL UNIQUE,
status text NOT NULL DEFAULT 'in_progress' CHECK (status IN ('in_progress','completed','cancelled','disputed')),
created_at timestamptz NOT NULL DEFAULT now(),
completed_at timestamptz,
FOREIGN KEY (initial_proposal_id,brand_workspace_id,creator_workspace_id) REFERENCES proposals(id,brand_workspace_id,creator_workspace_id),
UNIQUE (id,brand_workspace_id,creator_workspace_id)
```

### `amendment_requests`
Links a negotiation to the existing collaboration, rather than creating a duplicate partnership.
```sql
proposal_id uuid PRIMARY KEY,
collaboration_id uuid NOT NULL,
brand_workspace_id uuid NOT NULL,
creator_workspace_id uuid NOT NULL,
FOREIGN KEY (proposal_id,brand_workspace_id,creator_workspace_id) REFERENCES proposals(id,brand_workspace_id,creator_workspace_id),
FOREIGN KEY (collaboration_id,brand_workspace_id,creator_workspace_id) REFERENCES collaborations(id,brand_workspace_id,creator_workspace_id)
```

### `agreements`
Accepted immutable commercial version; amendments create additional agreements.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
collaboration_id uuid NOT NULL REFERENCES collaborations(id),
proposal_id uuid NOT NULL UNIQUE,
proposal_version_id uuid NOT NULL UNIQUE,
revision_no integer NOT NULL CHECK (revision_no > 0),
accepted_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (proposal_version_id,proposal_id) REFERENCES proposal_versions(id,proposal_id),
UNIQUE (collaboration_id,revision_no),
UNIQUE (id,collaboration_id)
```

### `deliverables`
Working milestone, with optional origin in accepted offer terms.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
collaboration_id uuid NOT NULL REFERENCES collaborations(id),
agreement_id uuid NOT NULL,
source_spec_id uuid REFERENCES proposal_deliverables(id),
created_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
title text NOT NULL,
description text,
due_on date NOT NULL,
quantity integer NOT NULL DEFAULT 1 CHECK (quantity > 0),
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','submitted','changes_requested','approved','published','cancelled')),
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (agreement_id,collaboration_id) REFERENCES agreements(id,collaboration_id),
UNIQUE (id,collaboration_id)
```

### `deliverable_assignments`
Assign an operational task to eligible internal employee; not a new commercial obligation.
```sql
deliverable_id uuid NOT NULL REFERENCES deliverables(id),
membership_id uuid NOT NULL REFERENCES memberships(id),
assigned_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
assigned_at timestamptz NOT NULL DEFAULT now(),
status text NOT NULL DEFAULT 'active' CHECK (status IN ('active','revoked')),
PRIMARY KEY (deliverable_id,membership_id)
```

### `files`
Private object storage metadata; URLs issued by backend, not public bucket paths.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
owner_workspace_id uuid NOT NULL REFERENCES workspaces(id),
uploaded_actor_id uuid NOT NULL,
storage_key text UNIQUE,
external_url text,
filename text NOT NULL,
mime_type text,
size_bytes bigint CHECK (size_bytes >= 0),
scan_status text NOT NULL DEFAULT 'pending' CHECK (scan_status IN ('pending','clean','rejected','external')),
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (uploaded_actor_id,owner_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id),
CHECK ((storage_key IS NOT NULL) <> (external_url IS NOT NULL))
```

### `collaboration_files`
Explicit sharing of files within collaboration.
```sql
collaboration_id uuid NOT NULL REFERENCES collaborations(id),
file_id uuid NOT NULL REFERENCES files(id),
category text NOT NULL,
shared_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
shared_at timestamptz NOT NULL DEFAULT now(),
PRIMARY KEY (collaboration_id,file_id)
```

### `submissions`
Immutable creator content versions.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
deliverable_id uuid NOT NULL REFERENCES deliverables(id),
version_no integer NOT NULL CHECK (version_no > 0),
submitted_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
note text,
created_at timestamptz NOT NULL DEFAULT now(),
UNIQUE (deliverable_id,version_no)
```

### `submission_files`
One submission can reference several shared media files.
```sql
submission_id uuid NOT NULL REFERENCES submissions(id),
file_id uuid NOT NULL REFERENCES files(id),
PRIMARY KEY (submission_id,file_id)
```

### `content_reviews`
Brand decision about exact submitted version.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
submission_id uuid NOT NULL UNIQUE REFERENCES submissions(id),
reviewed_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
decision text NOT NULL CHECK (decision IN ('approved','changes_requested')),
feedback text,
created_at timestamptz NOT NULL DEFAULT now(),
CHECK (decision <> 'changes_requested' OR length(trim(coalesce(feedback,''))) > 0)
```

### `publications`
Record approved content publication(s), manually supplied URLs.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
submission_id uuid NOT NULL REFERENCES submissions(id),
actor_id uuid NOT NULL REFERENCES actor_contexts(id),
platform text NOT NULL,
url text NOT NULL,
published_at timestamptz NOT NULL,
created_at timestamptz NOT NULL DEFAULT now(),
UNIQUE (submission_id,url)
```

### `performance_reports`
Versioned self-reported collaboration results; no imported analytics.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
collaboration_id uuid NOT NULL REFERENCES collaborations(id),
reported_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
version_no integer NOT NULL CHECK (version_no > 0),
views bigint CHECK (views >= 0),
engagement_pct numeric(7,3) CHECK (engagement_pct BETWEEN 0 AND 100),
clicks bigint CHECK (clicks >= 0),
source_url text,
note text,
measured_at timestamptz NOT NULL,
created_at timestamptz NOT NULL DEFAULT now(),
UNIQUE (collaboration_id,version_no)
```

### `completion_decisions`
Each actual contracting party confirms completion.
```sql
collaboration_id uuid NOT NULL REFERENCES collaborations(id),
party_workspace_id uuid NOT NULL REFERENCES workspaces(id),
actor_id uuid NOT NULL,
confirmed_at timestamptz NOT NULL DEFAULT now(),
PRIMARY KEY (collaboration_id,party_workspace_id),
FOREIGN KEY (actor_id,party_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id)
```

### `cancellation_requests`
Cancellation is requested, never silently deletes obligations.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
collaboration_id uuid NOT NULL REFERENCES collaborations(id),
requested_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
reason text NOT NULL,
detail text,
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','accepted','declined','escalated','withdrawn')),
created_at timestamptz NOT NULL DEFAULT now()
```

### `reviews`
Mutual feedback; one review per contracting side after completion.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
collaboration_id uuid NOT NULL REFERENCES collaborations(id),
reviewer_workspace_id uuid NOT NULL REFERENCES workspaces(id),
reviewee_workspace_id uuid NOT NULL REFERENCES workspaces(id),
actor_id uuid NOT NULL,
rating smallint NOT NULL CHECK (rating BETWEEN 1 AND 5),
body text NOT NULL,
status text NOT NULL DEFAULT 'published' CHECK (status IN ('published','hidden')),
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (actor_id,reviewer_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id),
CHECK (reviewer_workspace_id <> reviewee_workspace_id),
UNIQUE (collaboration_id,reviewer_workspace_id)
```

## Communication

### `conversations`
Private conversation; optional business context.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
collaboration_id uuid REFERENCES collaborations(id),
proposal_id uuid REFERENCES proposals(id),
created_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
subject text,
created_at timestamptz NOT NULL DEFAULT now()
```

### `conversation_participants`
Workspace-level participants. Agencies act via live delegation, not automatic membership.
```sql
conversation_id uuid NOT NULL REFERENCES conversations(id),
workspace_id uuid NOT NULL REFERENCES workspaces(id),
joined_at timestamptz NOT NULL DEFAULT now(),
left_at timestamptz,
PRIMARY KEY (conversation_id,workspace_id)
```

### `messages`
Actor attribution and represented sender. Message belongs to conversation.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
conversation_id uuid NOT NULL,
sender_workspace_id uuid NOT NULL,
sender_actor_id uuid NOT NULL,
body text,
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (conversation_id,sender_workspace_id) REFERENCES conversation_participants(conversation_id,workspace_id),
FOREIGN KEY (sender_actor_id,sender_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id)
```

### `message_attachments`
Files linked to messages.
```sql
message_id uuid NOT NULL REFERENCES messages(id),
file_id uuid NOT NULL REFERENCES files(id),
PRIMARY KEY (message_id,file_id)
```

### `conversation_read_states`
Read cursor per employee, not a shared organization read flag.
```sql
conversation_id uuid NOT NULL REFERENCES conversations(id),
membership_id uuid NOT NULL REFERENCES memberships(id),
last_read_at timestamptz NOT NULL DEFAULT now(),
PRIMARY KEY (conversation_id,membership_id)
```

### `calendar_events`
Meetings, deadlines, publication events; UTC instants + display timezone.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
owner_workspace_id uuid NOT NULL REFERENCES workspaces(id),
created_actor_id uuid NOT NULL,
collaboration_id uuid REFERENCES collaborations(id),
campaign_id uuid REFERENCES campaigns(id),
kind text NOT NULL CHECK (kind IN ('meeting','deadline','publication')),
title text NOT NULL,
agenda text,
meeting_url text,
starts_at timestamptz NOT NULL,
ends_at timestamptz NOT NULL,
timezone text NOT NULL DEFAULT 'Africa/Tunis',
status text NOT NULL DEFAULT 'scheduled' CHECK (status IN ('scheduled','invitation_pending','confirmed','cancelled','completed')),
version_no integer NOT NULL DEFAULT 1 CHECK (version_no > 0),
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (created_actor_id,owner_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id),
CHECK (ends_at >= starts_at)
```

### `event_participants`
Invitation/RSVP for each workspace and current schedule version.
```sql
event_id uuid NOT NULL REFERENCES calendar_events(id),
workspace_id uuid NOT NULL REFERENCES workspaces(id),
event_version integer NOT NULL CHECK (event_version > 0),
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','accepted','declined')),
responded_actor_id uuid REFERENCES actor_contexts(id),
responded_at timestamptz,
PRIMARY KEY (event_id,workspace_id,event_version)
```

### `workspace_availability`
Recurring preferred meeting windows; optional, not guaranteed availability.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
workspace_id uuid NOT NULL REFERENCES workspaces(id),
weekday smallint NOT NULL CHECK (weekday BETWEEN 1 AND 7),
start_time time NOT NULL,
end_time time NOT NULL,
timezone text NOT NULL DEFAULT 'Africa/Tunis',
CHECK (end_time > start_time)
```

## Finance

### `payment_obligations`
Manual financial obligations: collaboration fees separate from agency fees or commissions.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
kind text NOT NULL CHECK (kind IN ('creator_fee','agency_service_fee','agency_commission')),
collaboration_id uuid REFERENCES collaborations(id),
agreement_id uuid,
mandate_id uuid REFERENCES agency_mandates(id),
payer_workspace_id uuid NOT NULL REFERENCES workspaces(id),
payee_workspace_id uuid NOT NULL REFERENCES workspaces(id),
label text NOT NULL,
amount numeric(14,3) NOT NULL CHECK (amount > 0),
currency char(3) NOT NULL DEFAULT 'TND' CHECK (currency = 'TND'),
due_on date NOT NULL,
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','reported','paid','disputed','cancelled')),
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (agreement_id,collaboration_id) REFERENCES agreements(id,collaboration_id),
CHECK (payer_workspace_id <> payee_workspace_id),
CHECK ((kind = 'creator_fee' AND collaboration_id IS NOT NULL AND agreement_id IS NOT NULL AND mandate_id IS NULL) OR (kind <> 'creator_fee' AND mandate_id IS NOT NULL AND agreement_id IS NULL))
```

### `payment_reports`
Payer reports an off-platform transfer; payee confirms or rejects the exact report.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
obligation_id uuid NOT NULL REFERENCES payment_obligations(id),
reported_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
method text NOT NULL CHECK (method IN ('bank_transfer','cash','other')),
reference text NOT NULL,
proof_file_id uuid REFERENCES files(id),
reported_at timestamptz NOT NULL DEFAULT now(),
confirmed_actor_id uuid REFERENCES actor_contexts(id),
resolved_at timestamptz,
status text NOT NULL DEFAULT 'reported' CHECK (status IN ('reported','confirmed','rejected')),
CHECK (status = 'reported' OR (confirmed_actor_id IS NOT NULL AND resolved_at IS NOT NULL))
```

### `invoice_records`
Preview or external invoice reference, not a certified tax invoice generator.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
obligation_id uuid NOT NULL REFERENCES payment_obligations(id),
reference text NOT NULL,
kind text NOT NULL DEFAULT 'preview' CHECK (kind IN ('preview','external')),
file_id uuid REFERENCES files(id),
created_at timestamptz NOT NULL DEFAULT now()
```

### `client_budget_records`
Separate client budget/agency planning record; campaign budgets are not agency revenue.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
mandate_id uuid NOT NULL REFERENCES agency_mandates(id),
period_start date NOT NULL,
period_end date NOT NULL,
amount numeric(14,3) NOT NULL CHECK (amount >= 0),
currency char(3) NOT NULL DEFAULT 'TND' CHECK (currency = 'TND'),
created_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
CHECK (period_end >= period_start),
UNIQUE (mandate_id,period_start,period_end)
```

## Governance

### `notifications`
Individual recipient notification with optional workspace context.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
recipient_user_id uuid NOT NULL REFERENCES users(id),
workspace_id uuid REFERENCES workspaces(id),
kind text NOT NULL,
resource_type text,
resource_id uuid,
message text NOT NULL,
read_at timestamptz,
created_at timestamptz NOT NULL DEFAULT now()
```

### `moderation_cases`
Verification, reports, disputes, cancellations and agency oversight.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
kind text NOT NULL CHECK (kind IN ('verification','profile_report','dispute','cancellation','agency_report','other')),
subject_workspace_id uuid REFERENCES workspaces(id),
subject_user_id uuid REFERENCES users(id),
collaboration_id uuid REFERENCES collaborations(id),
cancellation_request_id uuid REFERENCES cancellation_requests(id),
reported_by_user_id uuid NOT NULL REFERENCES users(id),
reported_actor_id uuid REFERENCES actor_contexts(id),
detail text NOT NULL,
status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','in_review','more_info','resolved','rejected','escalated')),
created_at timestamptz NOT NULL DEFAULT now(),
CHECK (num_nonnulls(subject_workspace_id,subject_user_id,collaboration_id,cancellation_request_id) >= 1)
```

### `moderation_evidence`
Restricted evidence for moderation case.
```sql
case_id uuid NOT NULL REFERENCES moderation_cases(id),
file_id uuid NOT NULL REFERENCES files(id),
PRIMARY KEY (case_id,file_id)
```

### `moderation_decisions`
Append-only decisions by authorized platform staff.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
case_id uuid NOT NULL REFERENCES moderation_cases(id),
admin_user_id uuid NOT NULL REFERENCES platform_admins(user_id),
decision text NOT NULL,
note text,
created_at timestamptz NOT NULL DEFAULT now()
```

### `activity_logs`
Append-only audit events; avoid passwords/tokens/sensitive message bodies.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
actor_user_id uuid NOT NULL REFERENCES users(id),
actor_context_id uuid REFERENCES actor_contexts(id),
resource_workspace_id uuid REFERENCES workspaces(id),
action text NOT NULL,
resource_type text NOT NULL,
resource_id uuid,
previous_values jsonb,
new_values jsonb,
created_at timestamptz NOT NULL DEFAULT now()
```

## Subscriptions

### `plans`
Versioned commercial catalog. Prices remain proposals until approved.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
workspace_type text NOT NULL CHECK (workspace_type IN ('brand','creator','agency')),
code text NOT NULL,
version_no integer NOT NULL CHECK (version_no > 0),
name text NOT NULL,
monthly_price numeric(14,3) NOT NULL CHECK (monthly_price >= 0),
annual_price numeric(14,3) NOT NULL CHECK (annual_price >= 0),
currency char(3) NOT NULL DEFAULT 'TND' CHECK (currency = 'TND'),
is_published boolean NOT NULL DEFAULT false,
UNIQUE (code,version_no),
UNIQUE (id,workspace_type)
```

### `plan_entitlements`
Feature flags and limits; NULL limit means unlimited only when enabled.
```sql
plan_id uuid NOT NULL REFERENCES plans(id),
feature_code text NOT NULL,
enabled boolean NOT NULL DEFAULT true,
limit_value integer CHECK (limit_value >= 0),
PRIMARY KEY (plan_id,feature_code)
```

### `subscriptions`
Workspace billing ownership, no live provider charge in MVP design.
```sql
id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
workspace_id uuid NOT NULL,
workspace_type text NOT NULL,
plan_id uuid NOT NULL,
billing_cycle text NOT NULL CHECK (billing_cycle IN ('monthly','yearly')),
status text NOT NULL CHECK (status IN ('trial','active','past_due','cancelled','expired')),
starts_at timestamptz NOT NULL,
ends_at timestamptz,
created_at timestamptz NOT NULL DEFAULT now(),
FOREIGN KEY (workspace_id,workspace_type) REFERENCES workspaces(id,type),
FOREIGN KEY (plan_id,workspace_type) REFERENCES plans(id,workspace_type),
CHECK (ends_at IS NULL OR ends_at > starts_at)
```
