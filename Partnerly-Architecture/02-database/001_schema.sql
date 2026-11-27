-- Partnerly V3.1 | PostgreSQL 15+ | fresh development database only
-- Run via psql -v ON_ERROR_STOP=1 -f 001_schema.sql
BEGIN;
CREATE SCHEMA partnerly;
SET LOCAL search_path TO partnerly, public;

-- Personal identity; credentials are not organization credentials.
CREATE TABLE users (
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
);

-- External or internal authentication identity. Store hashes only for local password provider.
CREATE TABLE auth_identities (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id uuid NOT NULL REFERENCES users(id),
  provider text NOT NULL,
  provider_subject text NOT NULL,
  password_hash text,
  CHECK ((provider = 'password' AND password_hash IS NOT NULL) OR (provider <> 'password' AND password_hash IS NULL)),
  UNIQUE (provider,provider_subject),
  UNIQUE (user_id,provider),
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Hashed single-use email verification and password recovery tokens.
CREATE TABLE auth_tokens (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id uuid NOT NULL REFERENCES users(id),
  purpose text NOT NULL CHECK (purpose IN ('verify_email','reset_password')),
  token_hash text NOT NULL UNIQUE,
  expires_at timestamptz NOT NULL,
  consumed_at timestamptz,
  created_at timestamptz NOT NULL DEFAULT now(),
  CHECK (expires_at > created_at)
);

-- Revocable refresh-token sessions if authentication is self-managed.
CREATE TABLE sessions (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id uuid NOT NULL REFERENCES users(id),
  refresh_token_hash text NOT NULL UNIQUE,
  expires_at timestamptz NOT NULL,
  revoked_at timestamptz,
  created_at timestamptz NOT NULL DEFAULT now(),
  CHECK (expires_at > created_at)
);

-- Professional entity; ownership and resource scope are independent of personal login.
CREATE TABLE workspaces (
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
);

-- Predefined workspace roles, scoped by workspace type.
CREATE TABLE roles (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  workspace_type text NOT NULL CHECK (workspace_type IN ('brand','creator','agency')),
  code text NOT NULL,
  name text NOT NULL,
  UNIQUE (workspace_type,code),
  UNIQUE (id,workspace_type)
);

-- Stable action-level permission vocabulary.
CREATE TABLE permissions (
  code text PRIMARY KEY,
  description text NOT NULL
);

-- Role grants.
CREATE TABLE role_permissions (
  role_id uuid NOT NULL REFERENCES roles(id),
  permission_code text NOT NULL REFERENCES permissions(code),
  PRIMARY KEY (role_id,permission_code)
);

-- Many-to-many users/workspaces; one role per membership in MVP.
CREATE TABLE memberships (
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
);

-- Email-bound, expiring, one-time organization invitation.
CREATE TABLE invitations (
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
);

-- Personal preferences, not organization preferences.
CREATE TABLE user_preferences (
  user_id uuid PRIMARY KEY REFERENCES users(id),
  locale text NOT NULL DEFAULT 'en',
  timezone text NOT NULL DEFAULT 'Africa/Tunis',
  email_notifications boolean NOT NULL DEFAULT true,
  last_workspace_id uuid REFERENCES workspaces(id)
);

-- Records explicit acceptance of terms/privacy versions on signup.
CREATE TABLE terms_acceptances (
  user_id uuid NOT NULL REFERENCES users(id),
  document_type text NOT NULL CHECK (document_type IN ('terms','privacy')),
  document_version text NOT NULL,
  accepted_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (user_id,document_type,document_version)
);

-- Explicit platform-level privilege; never granted via public registration.
CREATE TABLE platform_admins (
  user_id uuid PRIMARY KEY REFERENCES users(id),
  role text NOT NULL CHECK (role IN ('admin','moderator')),
  granted_by uuid REFERENCES users(id),
  active boolean NOT NULL DEFAULT true,
  granted_at timestamptz NOT NULL DEFAULT now()
);

-- Brand subtype; exactly one corresponding subtype is created in onboarding transaction.
CREATE TABLE brand_profiles (
  workspace_id uuid PRIMARY KEY,
  workspace_type text NOT NULL DEFAULT 'brand' CHECK (workspace_type = 'brand'),
  industry text,
  contact_name text,
  registration_number text,
  business_address text,
  contact_email text,
  target_audience text,
  FOREIGN KEY (workspace_id,workspace_type) REFERENCES workspaces(id,type)
);

-- Creator subtype; exactly one corresponding subtype is created in onboarding transaction.
CREATE TABLE creator_profiles (
  workspace_id uuid PRIMARY KEY,
  workspace_type text NOT NULL DEFAULT 'creator' CHECK (workspace_type = 'creator'),
  starting_rate numeric(14,3) CHECK (starting_rate >= 0),
  availability text NOT NULL DEFAULT 'available' CHECK (availability IN ('available','limited','unavailable')),
  show_rates boolean NOT NULL DEFAULT true,
  portfolio_url text,
  FOREIGN KEY (workspace_id,workspace_type) REFERENCES workspaces(id,type)
);

-- Agency subtype; exactly one corresponding subtype is created in onboarding transaction.
CREATE TABLE agency_profiles (
  workspace_id uuid PRIMARY KEY,
  workspace_type text NOT NULL DEFAULT 'agency' CHECK (workspace_type = 'agency'),
  agency_type text NOT NULL CHECK (agency_type IN ('brand','creator','both')),
  registration_number text,
  business_address text,
  contact_email text,
  phone text,
  FOREIGN KEY (workspace_id,workspace_type) REFERENCES workspaces(id,type)
);

-- Directory taxonomy.
CREATE TABLE categories (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  name text NOT NULL UNIQUE,
  slug text NOT NULL UNIQUE
);

-- Many-to-many category tagging.
CREATE TABLE workspace_categories (
  workspace_id uuid NOT NULL REFERENCES workspaces(id),
  category_id uuid NOT NULL REFERENCES categories(id),
  PRIMARY KEY (workspace_id,category_id)
);

-- Professional languages.
CREATE TABLE workspace_languages (
  workspace_id uuid NOT NULL REFERENCES workspaces(id),
  language_code text NOT NULL,
  PRIMARY KEY (workspace_id,language_code)
);

-- Manually provided social profile links; no OAuth/social ingestion in MVP.
CREATE TABLE social_accounts (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  workspace_id uuid NOT NULL REFERENCES workspaces(id),
  platform text NOT NULL,
  handle text NOT NULL,
  url text NOT NULL,
  UNIQUE (workspace_id,platform,handle),
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Self-reported audience numbers, demographics and source date.
CREATE TABLE audience_snapshots (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  social_account_id uuid NOT NULL REFERENCES social_accounts(id),
  followers bigint CHECK (followers >= 0),
  engagement_pct numeric(7,3) CHECK (engagement_pct BETWEEN 0 AND 100),
  demographics jsonb NOT NULL DEFAULT '{}'::jsonb,
  source text NOT NULL DEFAULT 'self_reported' CHECK (source = 'self_reported'),
  measured_at timestamptz NOT NULL,
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Creator or organization selected work.
CREATE TABLE portfolio_items (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  workspace_id uuid NOT NULL REFERENCES workspaces(id),
  title text NOT NULL,
  description text,
  media_url text,
  external_url text,
  sort_order integer NOT NULL DEFAULT 0,
  is_public boolean NOT NULL DEFAULT true,
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Indicative creator service prices, not binding proposals.
CREATE TABLE rate_cards (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
  service text NOT NULL,
  amount numeric(14,3) NOT NULL CHECK (amount >= 0),
  currency char(3) NOT NULL DEFAULT 'TND' CHECK (currency = 'TND'),
  active boolean NOT NULL DEFAULT true,
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Organization-wide shortlist, with individual actor attribution.
CREATE TABLE saved_profiles (
  workspace_id uuid NOT NULL REFERENCES workspaces(id),
  saved_workspace_id uuid NOT NULL REFERENCES workspaces(id),
  saved_by_membership_id uuid NOT NULL,
  saved_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (workspace_id,saved_workspace_id),
  FOREIGN KEY (saved_by_membership_id,workspace_id) REFERENCES memberships(id,workspace_id),
  CHECK (workspace_id <> saved_workspace_id)
);

-- Delegated relationship, never ownership or direct membership of client.
CREATE TABLE agency_mandates (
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
);

-- Versioned delegated permissions and commercial terms; active version chosen only on client acceptance.
CREATE TABLE mandate_versions (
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
);

-- Permissions for a specific mandate version, not the entire client account.
CREATE TABLE mandate_permissions (
  mandate_version_id uuid NOT NULL REFERENCES mandate_versions(id),
  permission_code text NOT NULL REFERENCES permissions(code),
  PRIMARY KEY (mandate_version_id,permission_code)
);

-- Employee-to-mandate assignment, composite FKs guarantee same agency.
CREATE TABLE client_assignments (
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
);

-- Proposed agency client assignments included in employee invitation, activated only after acceptance.
CREATE TABLE invitation_mandates (
  invitation_id uuid NOT NULL REFERENCES invitations(id),
  mandate_id uuid NOT NULL REFERENCES agency_mandates(id),
  PRIMARY KEY (invitation_id,mandate_id)
);

-- Agency shortlist of creators, without representation rights.
CREATE TABLE creator_network (
  agency_workspace_id uuid NOT NULL REFERENCES agency_profiles(workspace_id),
  creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
  added_by_membership_id uuid NOT NULL,
  created_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (agency_workspace_id,creator_workspace_id),
  FOREIGN KEY (added_by_membership_id,agency_workspace_id) REFERENCES memberships(id,workspace_id)
);

-- Immutable attribution for business mutations; direct actor or agency acting for a represented workspace.
CREATE TABLE actor_contexts (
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
);

-- Brand-owned campaign, optionally created by authorized agency.
CREATE TABLE campaigns (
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
);

-- Campaign responsibilities for authorized organization employees, including agency staff.
CREATE TABLE campaign_assignments (
  campaign_id uuid NOT NULL REFERENCES campaigns(id),
  membership_id uuid NOT NULL REFERENCES memberships(id),
  assigned_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  responsibility text NOT NULL,
  status text NOT NULL DEFAULT 'active' CHECK (status IN ('active','revoked')),
  assigned_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (campaign_id,membership_id,responsibility)
);

-- Platforms requested by campaign.
CREATE TABLE campaign_platforms (
  campaign_id uuid NOT NULL REFERENCES campaigns(id),
  platform text NOT NULL,
  PRIMARY KEY (campaign_id,platform)
);

-- Expected deliverables and criteria.
CREATE TABLE campaign_requirements (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  campaign_id uuid NOT NULL REFERENCES campaigns(id),
  title text NOT NULL,
  description text,
  quantity integer NOT NULL DEFAULT 1 CHECK (quantity > 0),
  due_on date
);

-- Private campaign invitation to a specific creator.
CREATE TABLE campaign_invites (
  campaign_id uuid NOT NULL REFERENCES campaigns(id),
  creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
  status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','accepted','declined','revoked')),
  created_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  created_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (campaign_id,creator_workspace_id)
);

-- One creator application per campaign.
CREATE TABLE campaign_applications (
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
);

-- One negotiation thread between one brand and one creator; optional campaign/application.
CREATE TABLE proposals (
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
);

-- Append-only offer terms, each counteroffer is a new version.
CREATE TABLE proposal_versions (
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
);

-- Immutable deliverable specifications for an offer version.
CREATE TABLE proposal_deliverables (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  proposal_version_id uuid NOT NULL REFERENCES proposal_versions(id),
  title text NOT NULL,
  description text,
  quantity integer NOT NULL DEFAULT 1 CHECK (quantity > 0),
  due_on date NOT NULL,
  UNIQUE (id,proposal_version_id)
);

-- Separate represented-party approval to send and acceptance of exact version.
CREATE TABLE proposal_decisions (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  proposal_version_id uuid NOT NULL REFERENCES proposal_versions(id),
  party_workspace_id uuid NOT NULL REFERENCES workspaces(id),
  actor_id uuid NOT NULL,
  kind text NOT NULL CHECK (kind IN ('authorize_send','accept','decline','withdraw')),
  note text,
  created_at timestamptz NOT NULL DEFAULT now(),
  FOREIGN KEY (actor_id,party_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id),
  UNIQUE (proposal_version_id,party_workspace_id,kind)
);

-- Shared private partnership between a brand and a creator.
CREATE TABLE collaborations (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  brand_workspace_id uuid NOT NULL REFERENCES brand_profiles(workspace_id),
  creator_workspace_id uuid NOT NULL REFERENCES creator_profiles(workspace_id),
  initial_proposal_id uuid NOT NULL UNIQUE,
  status text NOT NULL DEFAULT 'in_progress' CHECK (status IN ('in_progress','completed','cancelled','disputed')),
  created_at timestamptz NOT NULL DEFAULT now(),
  completed_at timestamptz,
  FOREIGN KEY (initial_proposal_id,brand_workspace_id,creator_workspace_id) REFERENCES proposals(id,brand_workspace_id,creator_workspace_id),
  UNIQUE (id,brand_workspace_id,creator_workspace_id)
);

-- Links a negotiation to the existing collaboration, rather than creating a duplicate partnership.
CREATE TABLE amendment_requests (
  proposal_id uuid PRIMARY KEY,
  collaboration_id uuid NOT NULL,
  brand_workspace_id uuid NOT NULL,
  creator_workspace_id uuid NOT NULL,
  FOREIGN KEY (proposal_id,brand_workspace_id,creator_workspace_id) REFERENCES proposals(id,brand_workspace_id,creator_workspace_id),
  FOREIGN KEY (collaboration_id,brand_workspace_id,creator_workspace_id) REFERENCES collaborations(id,brand_workspace_id,creator_workspace_id)
);

-- Accepted immutable commercial version; amendments create additional agreements.
CREATE TABLE agreements (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  collaboration_id uuid NOT NULL REFERENCES collaborations(id),
  proposal_id uuid NOT NULL UNIQUE,
  proposal_version_id uuid NOT NULL UNIQUE,
  revision_no integer NOT NULL CHECK (revision_no > 0),
  accepted_at timestamptz NOT NULL DEFAULT now(),
  FOREIGN KEY (proposal_version_id,proposal_id) REFERENCES proposal_versions(id,proposal_id),
  UNIQUE (collaboration_id,revision_no),
  UNIQUE (id,collaboration_id)
);

-- Working milestone, with optional origin in accepted offer terms.
CREATE TABLE deliverables (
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
);

-- Assign an operational task to eligible internal employee; not a new commercial obligation.
CREATE TABLE deliverable_assignments (
  deliverable_id uuid NOT NULL REFERENCES deliverables(id),
  membership_id uuid NOT NULL REFERENCES memberships(id),
  assigned_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  assigned_at timestamptz NOT NULL DEFAULT now(),
  status text NOT NULL DEFAULT 'active' CHECK (status IN ('active','revoked')),
  PRIMARY KEY (deliverable_id,membership_id)
);

-- Private object storage metadata; URLs issued by backend, not public bucket paths.
CREATE TABLE files (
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
);

-- Explicit sharing of files within collaboration.
CREATE TABLE collaboration_files (
  collaboration_id uuid NOT NULL REFERENCES collaborations(id),
  file_id uuid NOT NULL REFERENCES files(id),
  category text NOT NULL,
  shared_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  shared_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (collaboration_id,file_id)
);

-- Immutable creator content versions.
CREATE TABLE submissions (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  deliverable_id uuid NOT NULL REFERENCES deliverables(id),
  version_no integer NOT NULL CHECK (version_no > 0),
  submitted_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  note text,
  created_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (deliverable_id,version_no)
);

-- One submission can reference several shared media files.
CREATE TABLE submission_files (
  submission_id uuid NOT NULL REFERENCES submissions(id),
  file_id uuid NOT NULL REFERENCES files(id),
  PRIMARY KEY (submission_id,file_id)
);

-- Brand decision about exact submitted version.
CREATE TABLE content_reviews (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  submission_id uuid NOT NULL UNIQUE REFERENCES submissions(id),
  reviewed_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  decision text NOT NULL CHECK (decision IN ('approved','changes_requested')),
  feedback text,
  created_at timestamptz NOT NULL DEFAULT now(),
  CHECK (decision <> 'changes_requested' OR length(trim(coalesce(feedback,''))) > 0)
);

-- Record approved content publication(s), manually supplied URLs.
CREATE TABLE publications (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  submission_id uuid NOT NULL REFERENCES submissions(id),
  actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  platform text NOT NULL,
  url text NOT NULL,
  published_at timestamptz NOT NULL,
  created_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (submission_id,url)
);

-- Versioned self-reported collaboration results; no imported analytics.
CREATE TABLE performance_reports (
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
);

-- Each actual contracting party confirms completion.
CREATE TABLE completion_decisions (
  collaboration_id uuid NOT NULL REFERENCES collaborations(id),
  party_workspace_id uuid NOT NULL REFERENCES workspaces(id),
  actor_id uuid NOT NULL,
  confirmed_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (collaboration_id,party_workspace_id),
  FOREIGN KEY (actor_id,party_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id)
);

-- Cancellation is requested, never silently deletes obligations.
CREATE TABLE cancellation_requests (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  collaboration_id uuid NOT NULL REFERENCES collaborations(id),
  requested_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  reason text NOT NULL,
  detail text,
  status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','accepted','declined','escalated','withdrawn')),
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Mutual feedback; one review per contracting side after completion.
CREATE TABLE reviews (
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
);

-- Private conversation; optional business context.
CREATE TABLE conversations (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  collaboration_id uuid REFERENCES collaborations(id),
  proposal_id uuid REFERENCES proposals(id),
  created_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  subject text,
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Workspace-level participants. Agencies act via live delegation, not automatic membership.
CREATE TABLE conversation_participants (
  conversation_id uuid NOT NULL REFERENCES conversations(id),
  workspace_id uuid NOT NULL REFERENCES workspaces(id),
  joined_at timestamptz NOT NULL DEFAULT now(),
  left_at timestamptz,
  PRIMARY KEY (conversation_id,workspace_id)
);

-- Actor attribution and represented sender. Message belongs to conversation.
CREATE TABLE messages (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  conversation_id uuid NOT NULL,
  sender_workspace_id uuid NOT NULL,
  sender_actor_id uuid NOT NULL,
  body text,
  created_at timestamptz NOT NULL DEFAULT now(),
  FOREIGN KEY (conversation_id,sender_workspace_id) REFERENCES conversation_participants(conversation_id,workspace_id),
  FOREIGN KEY (sender_actor_id,sender_workspace_id) REFERENCES actor_contexts(id,represented_workspace_id)
);

-- Files linked to messages.
CREATE TABLE message_attachments (
  message_id uuid NOT NULL REFERENCES messages(id),
  file_id uuid NOT NULL REFERENCES files(id),
  PRIMARY KEY (message_id,file_id)
);

-- Read cursor per employee, not a shared organization read flag.
CREATE TABLE conversation_read_states (
  conversation_id uuid NOT NULL REFERENCES conversations(id),
  membership_id uuid NOT NULL REFERENCES memberships(id),
  last_read_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (conversation_id,membership_id)
);

-- Meetings, deadlines, publication events; UTC instants + display timezone.
CREATE TABLE calendar_events (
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
);

-- Invitation/RSVP for each workspace and current schedule version.
CREATE TABLE event_participants (
  event_id uuid NOT NULL REFERENCES calendar_events(id),
  workspace_id uuid NOT NULL REFERENCES workspaces(id),
  event_version integer NOT NULL CHECK (event_version > 0),
  status text NOT NULL DEFAULT 'pending' CHECK (status IN ('pending','accepted','declined')),
  responded_actor_id uuid REFERENCES actor_contexts(id),
  responded_at timestamptz,
  PRIMARY KEY (event_id,workspace_id,event_version)
);

-- Recurring preferred meeting windows; optional, not guaranteed availability.
CREATE TABLE workspace_availability (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  workspace_id uuid NOT NULL REFERENCES workspaces(id),
  weekday smallint NOT NULL CHECK (weekday BETWEEN 1 AND 7),
  start_time time NOT NULL,
  end_time time NOT NULL,
  timezone text NOT NULL DEFAULT 'Africa/Tunis',
  CHECK (end_time > start_time)
);

-- Manual financial obligations: collaboration fees separate from agency fees or commissions.
CREATE TABLE payment_obligations (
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
);

-- Payer reports an off-platform transfer; payee confirms or rejects the exact report.
CREATE TABLE payment_reports (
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
);

-- Preview or external invoice reference, not a certified tax invoice generator.
CREATE TABLE invoice_records (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  obligation_id uuid NOT NULL REFERENCES payment_obligations(id),
  reference text NOT NULL,
  kind text NOT NULL DEFAULT 'preview' CHECK (kind IN ('preview','external')),
  file_id uuid REFERENCES files(id),
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Separate client budget/agency planning record; campaign budgets are not agency revenue.
CREATE TABLE client_budget_records (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  mandate_id uuid NOT NULL REFERENCES agency_mandates(id),
  period_start date NOT NULL,
  period_end date NOT NULL,
  amount numeric(14,3) NOT NULL CHECK (amount >= 0),
  currency char(3) NOT NULL DEFAULT 'TND' CHECK (currency = 'TND'),
  created_actor_id uuid NOT NULL REFERENCES actor_contexts(id),
  CHECK (period_end >= period_start),
  UNIQUE (mandate_id,period_start,period_end)
);

-- Individual recipient notification with optional workspace context.
CREATE TABLE notifications (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  recipient_user_id uuid NOT NULL REFERENCES users(id),
  workspace_id uuid REFERENCES workspaces(id),
  kind text NOT NULL,
  resource_type text,
  resource_id uuid,
  message text NOT NULL,
  read_at timestamptz,
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Verification, reports, disputes, cancellations and agency oversight.
CREATE TABLE moderation_cases (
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
);

-- Restricted evidence for moderation case.
CREATE TABLE moderation_evidence (
  case_id uuid NOT NULL REFERENCES moderation_cases(id),
  file_id uuid NOT NULL REFERENCES files(id),
  PRIMARY KEY (case_id,file_id)
);

-- Append-only decisions by authorized platform staff.
CREATE TABLE moderation_decisions (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id uuid NOT NULL REFERENCES moderation_cases(id),
  admin_user_id uuid NOT NULL REFERENCES platform_admins(user_id),
  decision text NOT NULL,
  note text,
  created_at timestamptz NOT NULL DEFAULT now()
);

-- Append-only audit events; avoid passwords/tokens/sensitive message bodies.
CREATE TABLE activity_logs (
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
);

-- Versioned commercial catalog. Prices remain proposals until approved.
CREATE TABLE plans (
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
);

-- Feature flags and limits; NULL limit means unlimited only when enabled.
CREATE TABLE plan_entitlements (
  plan_id uuid NOT NULL REFERENCES plans(id),
  feature_code text NOT NULL,
  enabled boolean NOT NULL DEFAULT true,
  limit_value integer CHECK (limit_value >= 0),
  PRIMARY KEY (plan_id,feature_code)
);

-- Workspace billing ownership, no live provider charge in MVP design.
CREATE TABLE subscriptions (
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
);
CREATE UNIQUE INDEX users_email_ci_uq ON users (lower(trim(email)));
CREATE UNIQUE INDEX invitations_pending_uq ON invitations (workspace_id,lower(trim(email))) WHERE status='pending';
CREATE UNIQUE INDEX mandates_live_uq ON agency_mandates (agency_workspace_id,represented_workspace_id) WHERE status IN ('pending','active');
CREATE UNIQUE INDEX mandates_current_version_uq ON mandate_versions (mandate_id) WHERE status='accepted';
CREATE UNIQUE INDEX payment_report_open_uq ON payment_reports (obligation_id) WHERE status IN ('reported','confirmed');
CREATE UNIQUE INDEX subscription_current_uq ON subscriptions (workspace_id) WHERE status IN ('trial','active','past_due');
CREATE INDEX workspace_directory_idx ON workspaces(type,city,verification_status) WHERE status='active' AND visibility='public' AND discoverable;
CREATE INDEX campaign_visibility_idx ON campaigns(status,visibility,ends_on);
CREATE INDEX messages_thread_time_idx ON messages(conversation_id,created_at,id);
CREATE INDEX event_time_idx ON calendar_events(owner_workspace_id,starts_at);
CREATE INDEX notifications_unread_idx ON notifications(recipient_user_id,created_at DESC) WHERE read_at IS NULL;
CREATE INDEX audit_resource_idx ON activity_logs(resource_type,resource_id,created_at);
CREATE INDEX proposal_latest_idx ON proposal_versions(proposal_id,version_no DESC);
CREATE INDEX payment_due_idx ON payment_obligations(status,due_on);
CREATE INDEX ix_auth_identities_user_id ON auth_identities (user_id);
CREATE INDEX ix_auth_tokens_user_id ON auth_tokens (user_id);
CREATE INDEX ix_sessions_user_id ON sessions (user_id);
CREATE INDEX ix_workspaces_created_by ON workspaces (created_by);
CREATE INDEX ix_role_permissions_role_id ON role_permissions (role_id);
CREATE INDEX ix_memberships_user_id ON memberships (user_id);
CREATE INDEX ix_memberships_invited_by ON memberships (invited_by);
CREATE INDEX ix_memberships_workspace_id_workspace_type ON memberships (workspace_id,workspace_type);
CREATE INDEX ix_memberships_role_id_workspace_type ON memberships (role_id,workspace_type);
CREATE INDEX ix_invitations_accepted_by ON invitations (accepted_by);
CREATE INDEX ix_invitations_workspace_id_workspace_type ON invitations (workspace_id,workspace_type);
CREATE INDEX ix_invitations_role_id_workspace_type ON invitations (role_id,workspace_type);
CREATE INDEX ix_invitations_invited_by_membership_id_works ON invitations (invited_by_membership_id,workspace_id);
CREATE INDEX ix_user_preferences_last_workspace_id ON user_preferences (last_workspace_id);
CREATE INDEX ix_terms_acceptances_user_id ON terms_acceptances (user_id);
CREATE INDEX ix_platform_admins_granted_by ON platform_admins (granted_by);
CREATE INDEX ix_brand_profiles_workspace_id_workspace_type ON brand_profiles (workspace_id,workspace_type);
CREATE INDEX ix_creator_profiles_workspace_id_workspace_type ON creator_profiles (workspace_id,workspace_type);
CREATE INDEX ix_agency_profiles_workspace_id_workspace_type ON agency_profiles (workspace_id,workspace_type);
CREATE INDEX ix_workspace_categories_workspace_id ON workspace_categories (workspace_id);
CREATE INDEX ix_workspace_categories_category_id ON workspace_categories (category_id);
CREATE INDEX ix_workspace_languages_workspace_id ON workspace_languages (workspace_id);
CREATE INDEX ix_social_accounts_workspace_id ON social_accounts (workspace_id);
CREATE INDEX ix_audience_snapshots_social_account_id ON audience_snapshots (social_account_id);
CREATE INDEX ix_portfolio_items_workspace_id ON portfolio_items (workspace_id);
CREATE INDEX ix_rate_cards_creator_workspace_id ON rate_cards (creator_workspace_id);
CREATE INDEX ix_saved_profiles_workspace_id ON saved_profiles (workspace_id);
CREATE INDEX ix_saved_profiles_saved_workspace_id ON saved_profiles (saved_workspace_id);
CREATE INDEX ix_saved_profiles_saved_by_membership_id_workspa ON saved_profiles (saved_by_membership_id,workspace_id);
CREATE INDEX ix_agency_mandates_agency_workspace_id ON agency_mandates (agency_workspace_id);
CREATE INDEX ix_agency_mandates_represented_workspace_id ON agency_mandates (represented_workspace_id);
CREATE INDEX ix_agency_mandates_represented_workspace_id_repre ON agency_mandates (represented_workspace_id,represented_type);
CREATE INDEX ix_agency_mandates_created_by_membership_id_agenc ON agency_mandates (created_by_membership_id,agency_workspace_id);
CREATE INDEX ix_mandate_versions_mandate_id ON mandate_versions (mandate_id);
CREATE INDEX ix_mandate_versions_proposed_by_membership_id ON mandate_versions (proposed_by_membership_id);
CREATE INDEX ix_mandate_versions_accepted_by_membership_id ON mandate_versions (accepted_by_membership_id);
CREATE INDEX ix_mandate_permissions_mandate_version_id ON mandate_permissions (mandate_version_id);
CREATE INDEX ix_client_assignments_membership_id_agency_workspace ON client_assignments (membership_id,agency_workspace_id);
CREATE INDEX ix_client_assignments_mandate_id_agency_workspace_id ON client_assignments (mandate_id,agency_workspace_id);
CREATE INDEX ix_client_assignments_assigned_by_membership_id_agen ON client_assignments (assigned_by_membership_id,agency_workspace_id);
CREATE INDEX ix_invitation_mandates_invitation_id ON invitation_mandates (invitation_id);
CREATE INDEX ix_invitation_mandates_mandate_id ON invitation_mandates (mandate_id);
CREATE INDEX ix_creator_network_agency_workspace_id ON creator_network (agency_workspace_id);
CREATE INDEX ix_creator_network_creator_workspace_id ON creator_network (creator_workspace_id);
CREATE INDEX ix_creator_network_added_by_membership_id_agency_ ON creator_network (added_by_membership_id,agency_workspace_id);
CREATE INDEX ix_actor_contexts_represented_workspace_id ON actor_contexts (represented_workspace_id);
CREATE INDEX ix_actor_contexts_membership_id_acting_workspace ON actor_contexts (membership_id,acting_workspace_id);
CREATE INDEX ix_actor_contexts_mandate_id_acting_workspace_id ON actor_contexts (mandate_id,acting_workspace_id);
CREATE INDEX ix_actor_contexts_mandate_id_represented_workspa ON actor_contexts (mandate_id,represented_workspace_id);
CREATE INDEX ix_actor_contexts_mandate_version_id_mandate_id ON actor_contexts (mandate_version_id,mandate_id);
CREATE INDEX ix_campaigns_brand_workspace_id ON campaigns (brand_workspace_id);
CREATE INDEX ix_campaigns_created_actor_id_brand_workspa ON campaigns (created_actor_id,brand_workspace_id);
CREATE INDEX ix_campaign_assignments_campaign_id ON campaign_assignments (campaign_id);
CREATE INDEX ix_campaign_assignments_membership_id ON campaign_assignments (membership_id);
CREATE INDEX ix_campaign_assignments_assigned_actor_id ON campaign_assignments (assigned_actor_id);
CREATE INDEX ix_campaign_platforms_campaign_id ON campaign_platforms (campaign_id);
CREATE INDEX ix_campaign_requirements_campaign_id ON campaign_requirements (campaign_id);
CREATE INDEX ix_campaign_invites_campaign_id ON campaign_invites (campaign_id);
CREATE INDEX ix_campaign_invites_creator_workspace_id ON campaign_invites (creator_workspace_id);
CREATE INDEX ix_campaign_invites_created_actor_id ON campaign_invites (created_actor_id);
CREATE INDEX ix_campaign_applications_campaign_id ON campaign_applications (campaign_id);
CREATE INDEX ix_campaign_applications_creator_workspace_id ON campaign_applications (creator_workspace_id);
CREATE INDEX ix_campaign_applications_submitted_actor_id_creator_wor ON campaign_applications (submitted_actor_id,creator_workspace_id);
CREATE INDEX ix_proposals_brand_workspace_id ON proposals (brand_workspace_id);
CREATE INDEX ix_proposals_creator_workspace_id ON proposals (creator_workspace_id);
CREATE INDEX ix_proposals_created_actor_id ON proposals (created_actor_id);
CREATE INDEX ix_proposals_campaign_id_brand_workspace_id ON proposals (campaign_id,brand_workspace_id);
CREATE INDEX ix_proposals_application_id_campaign_id_cre ON proposals (application_id,campaign_id,creator_workspace_id);
CREATE INDEX ix_proposal_versions_proposal_id ON proposal_versions (proposal_id);
CREATE INDEX ix_proposal_versions_author_actor_id ON proposal_versions (author_actor_id);
CREATE INDEX ix_proposal_deliverables_proposal_version_id ON proposal_deliverables (proposal_version_id);
CREATE INDEX ix_proposal_decisions_proposal_version_id ON proposal_decisions (proposal_version_id);
CREATE INDEX ix_proposal_decisions_party_workspace_id ON proposal_decisions (party_workspace_id);
CREATE INDEX ix_proposal_decisions_actor_id_party_workspace_id ON proposal_decisions (actor_id,party_workspace_id);
CREATE INDEX ix_collaborations_brand_workspace_id ON collaborations (brand_workspace_id);
CREATE INDEX ix_collaborations_creator_workspace_id ON collaborations (creator_workspace_id);
CREATE INDEX ix_collaborations_initial_proposal_id_brand_work ON collaborations (initial_proposal_id,brand_workspace_id,creator_workspace_id);
CREATE INDEX ix_amendment_requests_proposal_id_brand_workspace_id ON amendment_requests (proposal_id,brand_workspace_id,creator_workspace_id);
CREATE INDEX ix_amendment_requests_collaboration_id_brand_workspa ON amendment_requests (collaboration_id,brand_workspace_id,creator_workspace_id);
CREATE INDEX ix_agreements_collaboration_id ON agreements (collaboration_id);
CREATE INDEX ix_agreements_proposal_version_id_proposal_i ON agreements (proposal_version_id,proposal_id);
CREATE INDEX ix_deliverables_collaboration_id ON deliverables (collaboration_id);
CREATE INDEX ix_deliverables_source_spec_id ON deliverables (source_spec_id);
CREATE INDEX ix_deliverables_created_actor_id ON deliverables (created_actor_id);
CREATE INDEX ix_deliverables_agreement_id_collaboration_id ON deliverables (agreement_id,collaboration_id);
CREATE INDEX ix_deliverable_assignments_deliverable_id ON deliverable_assignments (deliverable_id);
CREATE INDEX ix_deliverable_assignments_membership_id ON deliverable_assignments (membership_id);
CREATE INDEX ix_deliverable_assignments_assigned_actor_id ON deliverable_assignments (assigned_actor_id);
CREATE INDEX ix_files_owner_workspace_id ON files (owner_workspace_id);
CREATE INDEX ix_files_uploaded_actor_id_owner_worksp ON files (uploaded_actor_id,owner_workspace_id);
CREATE INDEX ix_collaboration_files_collaboration_id ON collaboration_files (collaboration_id);
CREATE INDEX ix_collaboration_files_file_id ON collaboration_files (file_id);
CREATE INDEX ix_collaboration_files_shared_actor_id ON collaboration_files (shared_actor_id);
CREATE INDEX ix_submissions_deliverable_id ON submissions (deliverable_id);
CREATE INDEX ix_submissions_submitted_actor_id ON submissions (submitted_actor_id);
CREATE INDEX ix_submission_files_submission_id ON submission_files (submission_id);
CREATE INDEX ix_submission_files_file_id ON submission_files (file_id);
CREATE INDEX ix_content_reviews_reviewed_actor_id ON content_reviews (reviewed_actor_id);
CREATE INDEX ix_publications_submission_id ON publications (submission_id);
CREATE INDEX ix_publications_actor_id ON publications (actor_id);
CREATE INDEX ix_performance_reports_collaboration_id ON performance_reports (collaboration_id);
CREATE INDEX ix_performance_reports_reported_actor_id ON performance_reports (reported_actor_id);
CREATE INDEX ix_completion_decisions_collaboration_id ON completion_decisions (collaboration_id);
CREATE INDEX ix_completion_decisions_party_workspace_id ON completion_decisions (party_workspace_id);
CREATE INDEX ix_completion_decisions_actor_id_party_workspace_id ON completion_decisions (actor_id,party_workspace_id);
CREATE INDEX ix_cancellation_requests_collaboration_id ON cancellation_requests (collaboration_id);
CREATE INDEX ix_cancellation_requests_requested_actor_id ON cancellation_requests (requested_actor_id);
CREATE INDEX ix_reviews_collaboration_id ON reviews (collaboration_id);
CREATE INDEX ix_reviews_reviewer_workspace_id ON reviews (reviewer_workspace_id);
CREATE INDEX ix_reviews_reviewee_workspace_id ON reviews (reviewee_workspace_id);
CREATE INDEX ix_reviews_actor_id_reviewer_workspace_id ON reviews (actor_id,reviewer_workspace_id);
CREATE INDEX ix_conversations_collaboration_id ON conversations (collaboration_id);
CREATE INDEX ix_conversations_proposal_id ON conversations (proposal_id);
CREATE INDEX ix_conversations_created_actor_id ON conversations (created_actor_id);
CREATE INDEX ix_conversation_participants_conversation_id ON conversation_participants (conversation_id);
CREATE INDEX ix_conversation_participants_workspace_id ON conversation_participants (workspace_id);
CREATE INDEX ix_messages_conversation_id_sender_workspa ON messages (conversation_id,sender_workspace_id);
CREATE INDEX ix_messages_sender_actor_id_sender_workspa ON messages (sender_actor_id,sender_workspace_id);
CREATE INDEX ix_message_attachments_message_id ON message_attachments (message_id);
CREATE INDEX ix_message_attachments_file_id ON message_attachments (file_id);
CREATE INDEX ix_conversation_read_states_conversation_id ON conversation_read_states (conversation_id);
CREATE INDEX ix_conversation_read_states_membership_id ON conversation_read_states (membership_id);
CREATE INDEX ix_calendar_events_owner_workspace_id ON calendar_events (owner_workspace_id);
CREATE INDEX ix_calendar_events_collaboration_id ON calendar_events (collaboration_id);
CREATE INDEX ix_calendar_events_campaign_id ON calendar_events (campaign_id);
CREATE INDEX ix_calendar_events_created_actor_id_owner_workspa ON calendar_events (created_actor_id,owner_workspace_id);
CREATE INDEX ix_event_participants_event_id ON event_participants (event_id);
CREATE INDEX ix_event_participants_workspace_id ON event_participants (workspace_id);
CREATE INDEX ix_event_participants_responded_actor_id ON event_participants (responded_actor_id);
CREATE INDEX ix_workspace_availability_workspace_id ON workspace_availability (workspace_id);
CREATE INDEX ix_payment_obligations_collaboration_id ON payment_obligations (collaboration_id);
CREATE INDEX ix_payment_obligations_mandate_id ON payment_obligations (mandate_id);
CREATE INDEX ix_payment_obligations_payer_workspace_id ON payment_obligations (payer_workspace_id);
CREATE INDEX ix_payment_obligations_payee_workspace_id ON payment_obligations (payee_workspace_id);
CREATE INDEX ix_payment_obligations_agreement_id_collaboration_id ON payment_obligations (agreement_id,collaboration_id);
CREATE INDEX ix_payment_reports_obligation_id ON payment_reports (obligation_id);
CREATE INDEX ix_payment_reports_reported_actor_id ON payment_reports (reported_actor_id);
CREATE INDEX ix_payment_reports_proof_file_id ON payment_reports (proof_file_id);
CREATE INDEX ix_payment_reports_confirmed_actor_id ON payment_reports (confirmed_actor_id);
CREATE INDEX ix_invoice_records_obligation_id ON invoice_records (obligation_id);
CREATE INDEX ix_invoice_records_file_id ON invoice_records (file_id);
CREATE INDEX ix_client_budget_records_mandate_id ON client_budget_records (mandate_id);
CREATE INDEX ix_client_budget_records_created_actor_id ON client_budget_records (created_actor_id);
CREATE INDEX ix_notifications_recipient_user_id ON notifications (recipient_user_id);
CREATE INDEX ix_notifications_workspace_id ON notifications (workspace_id);
CREATE INDEX ix_moderation_cases_subject_workspace_id ON moderation_cases (subject_workspace_id);
CREATE INDEX ix_moderation_cases_subject_user_id ON moderation_cases (subject_user_id);
CREATE INDEX ix_moderation_cases_collaboration_id ON moderation_cases (collaboration_id);
CREATE INDEX ix_moderation_cases_cancellation_request_id ON moderation_cases (cancellation_request_id);
CREATE INDEX ix_moderation_cases_reported_by_user_id ON moderation_cases (reported_by_user_id);
CREATE INDEX ix_moderation_cases_reported_actor_id ON moderation_cases (reported_actor_id);
CREATE INDEX ix_moderation_evidence_case_id ON moderation_evidence (case_id);
CREATE INDEX ix_moderation_evidence_file_id ON moderation_evidence (file_id);
CREATE INDEX ix_moderation_decisions_case_id ON moderation_decisions (case_id);
CREATE INDEX ix_moderation_decisions_admin_user_id ON moderation_decisions (admin_user_id);
CREATE INDEX ix_activity_logs_actor_user_id ON activity_logs (actor_user_id);
CREATE INDEX ix_activity_logs_actor_context_id ON activity_logs (actor_context_id);
CREATE INDEX ix_activity_logs_resource_workspace_id ON activity_logs (resource_workspace_id);
CREATE INDEX ix_plan_entitlements_plan_id ON plan_entitlements (plan_id);
CREATE INDEX ix_subscriptions_workspace_id_workspace_type ON subscriptions (workspace_id,workspace_type);
CREATE INDEX ix_subscriptions_plan_id_workspace_type ON subscriptions (plan_id,workspace_type);
-- Append-only business snapshots; application DB role must not own tables.
CREATE FUNCTION prevent_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN RAISE EXCEPTION 'Immutable record: %', TG_TABLE_NAME; END; $$;

CREATE TRIGGER immutable_actor_contexts BEFORE UPDATE OR DELETE ON actor_contexts FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_proposal_versions BEFORE UPDATE OR DELETE ON proposal_versions FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_proposal_deliverables BEFORE UPDATE OR DELETE ON proposal_deliverables FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_proposal_decisions BEFORE UPDATE OR DELETE ON proposal_decisions FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_agreements BEFORE UPDATE OR DELETE ON agreements FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_submissions BEFORE UPDATE OR DELETE ON submissions FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_submission_files BEFORE UPDATE OR DELETE ON submission_files FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_content_reviews BEFORE UPDATE OR DELETE ON content_reviews FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_publications BEFORE UPDATE OR DELETE ON publications FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_performance_reports BEFORE UPDATE OR DELETE ON performance_reports FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_moderation_decisions BEFORE UPDATE OR DELETE ON moderation_decisions FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
CREATE TRIGGER immutable_activity_logs BEFORE UPDATE OR DELETE ON activity_logs FOR EACH ROW EXECUTE FUNCTION prevent_mutation();
-- The application role should receive explicitly scoped access only. No public grants.
REVOKE ALL ON SCHEMA partnerly FROM PUBLIC;
REVOKE ALL ON ALL TABLES IN SCHEMA partnerly FROM PUBLIC;
COMMIT;
