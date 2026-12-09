# Domain model — read first

> **Implementation-aligned diagrams** (actual C# classes, use cases, sequences and an ERD generated from the EF Core model) are in [docs/diagrams](../../diagrams/README.md). Use those to explain the running code.
>
> These are planning diagrams, including entities deferred beyond V4b. They are not a one-to-one map of current C# classes or EF tables. See the [implemented architecture](../../architecture.md), [migration guide](../../../database/README.md) and [launch checklist](../../security.md) for the running application and its readiness. No database setup is required to read these diagrams.

These eight diagrams describe domain entities, behavior and conceptual cardinalities, not UI screens or ORM classes. Associations labelled 1..* or 0..2 express business invariants; the physical SQL may permit temporary intermediate rows within a transaction and the service must enforce the invariant at commit. Workspace is conceptually abstract; the database uses a typed parent plus a single matching subtype table. Membership is an association entity, not Employee inheritance. Agency representation is an association with versioned authority, never ownership of client data. Money is a value object (amount + TND currency); date/time and status are value types. Operations indicate responsibilities; they are not executable methods.

## Class diagrams (Mermaid)

### 01-identity
```mermaid
classDiagram
class User {
  +UUID id
  +String email
  +UserStatus status
  +verifyEmail()
}
class AuthIdentity
class AuthToken
class Session
class UserPreferences
class TermsAcceptance
class Workspace {
  <<abstract>>
  +UUID id
  +String name
  +WorkspaceStatus status
  +switchContext()
}
class Brand
class Creator
class Agency
class Membership {
  +MembershipStatus status
  +revoke()
}
class Role
class Permission
class Invitation {
  +DateTime expiresAt
  +accept()
  +revoke()
}
class PlatformAdmin
Workspace <|-- Brand
Workspace <|-- Creator
Workspace <|-- Agency
User "1" -- "0..*" Membership
Workspace "1" -- "1..*" Membership
Role "1" -- "0..*" Membership
Role "0..*" -- "0..*" Permission : grants
Workspace "1" -- "0..*" Invitation
Role "1" -- "0..*" Invitation
User "1" -- "0..*" AuthIdentity
User "1" -- "0..*" AuthToken
User "1" -- "0..*" Session
User "1" -- "0..1" UserPreferences
User "1" -- "0..*" TermsAcceptance
User "1" -- "0..1" PlatformAdmin
```

### 02-profiles
```mermaid
classDiagram
class Workspace
class Creator
class Category
class Language
class SocialAccount
class AudienceSnapshot {
  +Integer followers
  +Decimal engagementPct
  +DateTime measuredAt
}
class PortfolioItem
class RateCardEntry
class SavedProfile
class Membership
Workspace "0..*" -- "0..*" Category
Workspace "0..*" -- "0..*" Language
Workspace "1" *-- "0..*" SocialAccount
SocialAccount "1" *-- "0..*" AudienceSnapshot
Workspace "1" *-- "0..*" PortfolioItem
Creator "1" *-- "0..*" RateCardEntry
Workspace "1" -- "0..*" SavedProfile : saves
Workspace "1" -- "0..*" SavedProfile : target
Membership "1" -- "0..*" SavedProfile : actor
```

### 03-agency
```mermaid
classDiagram
class Workspace
class Agency
class Creator
class Membership
class Invitation
class Mandate {
  +MandateStatus status
  +revoke()
}
class MandateVersion {
  +int versionNo
  +boolean requiresApproval
  +Decimal commissionPct
  +accept()
}
class Permission
class ClientAssignment
class InvitationMandate
class CreatorNetworkEntry
class ActorContext {
  +UUID membershipId
  +UUID actingWorkspaceId
  +UUID representedWorkspaceId
  +UUID mandateVersionId
}
Agency "1" -- "0..*" Mandate : representative
Workspace "1" -- "0..*" Mandate : represented brand or creator
Mandate "1" *-- "1..*" MandateVersion
MandateVersion "0..*" -- "0..*" Permission
Membership "1" -- "0..*" ClientAssignment
Mandate "1" -- "0..*" ClientAssignment
Invitation "1" -- "0..*" InvitationMandate
Mandate "1" -- "0..*" InvitationMandate
Agency "1" -- "0..*" CreatorNetworkEntry
Creator "1" -- "0..*" CreatorNetworkEntry
Membership "1" -- "0..*" ActorContext
Workspace "1" -- "0..*" ActorContext : acting
Workspace "1" -- "0..*" ActorContext : represented
MandateVersion "0..1" -- "0..*" ActorContext
```

### 04-campaign-negotiation
```mermaid
classDiagram
class Brand
class Creator
class Membership
class ActorContext
class Campaign {
  +Money budget
  +Date startsOn
  +Date endsOn
  +publish()
  +close()
}
class CampaignRequirement
class CampaignPlatform
class CampaignAssignment
class CampaignInvite
class Application {
  +Money proposedFee
  +shortlist()
  +decline()
}
class Proposal {
  +ProposalStatus status
  +send()
  +counteroffer()
  +withdraw()
}
class OfferVersion {
  +int versionNo
  +Money totalFee
  +Decimal depositPct
  +Date startsOn
  +Date endsOn
  +String usageRights
  +int revisionLimit
}
class OfferDeliverable
class ProposalDecision
Brand "1" -- "0..*" Campaign
Campaign "1" *-- "0..*" CampaignRequirement
Campaign "1" *-- "0..*" CampaignPlatform
Campaign "1" -- "0..*" CampaignAssignment
Membership "1" -- "0..*" CampaignAssignment
Campaign "1" -- "0..*" CampaignInvite
Creator "1" -- "0..*" CampaignInvite
Campaign "1" -- "0..*" Application
Creator "1" -- "0..*" Application
Brand "1" -- "0..*" Proposal
Creator "1" -- "0..*" Proposal
Campaign "0..1" -- "0..*" Proposal
Application "0..1" -- "0..*" Proposal
Proposal "1" *-- "1..*" OfferVersion
OfferVersion "1" *-- "1..*" OfferDeliverable
OfferVersion "1" *-- "0..*" ProposalDecision
ActorContext "1" -- "0..*" OfferVersion : authors
ActorContext "1" -- "0..*" ProposalDecision : decides
```

### 05-collaboration
```mermaid
classDiagram
class Brand
class Creator
class Proposal
class OfferVersion
class Collaboration {
  +CollaborationStatus status
  +requestCompletion()
  +requestCancellation()
}
class AmendmentRequest
class Agreement {
  +int revisionNo
  +DateTime acceptedAt
}
class Deliverable {
  +Date dueOn
  +DeliverableStatus status
}
class DeliverableAssignment
class Membership
class Submission {
  +int versionNo
  +String note
}
class ContentReview {
  +ReviewDecision decision
  +String feedback
}
class Publication
class FileAsset
class CollaborationFile
class PerformanceReport
class CompletionDecision
class CancellationRequest
class Review
Brand "1" -- "0..*" Collaboration
Creator "1" -- "0..*" Collaboration
Proposal "1" -- "0..1" Collaboration : initial
Collaboration "1" *-- "1..*" Agreement
OfferVersion "1" -- "0..1" Agreement : accepted terms
Collaboration "1" -- "0..*" AmendmentRequest
Proposal "1" -- "0..1" AmendmentRequest
Agreement "1" -- "0..*" Deliverable
Collaboration "1" *-- "0..*" Deliverable
Deliverable "1" -- "0..*" DeliverableAssignment
Membership "1" -- "0..*" DeliverableAssignment
Deliverable "1" *-- "0..*" Submission
Submission "1" *-- "0..1" ContentReview
Submission "1" -- "0..*" Publication
Submission "0..*" -- "0..*" FileAsset
Collaboration "1" -- "0..*" CollaborationFile
FileAsset "1" -- "0..*" CollaborationFile
Collaboration "1" -- "0..*" PerformanceReport
Collaboration "1" -- "0..2" CompletionDecision
Collaboration "1" -- "0..*" CancellationRequest
Collaboration "1" -- "0..2" Review
```

### 06-communication
```mermaid
classDiagram
class Workspace
class Membership
class ActorContext
class Collaboration
class Proposal
class Campaign
class Conversation
class ConversationParticipant
class Message {
  +String body
  +DateTime createdAt
}
class FileAsset
class ReadState
class CalendarEvent {
  +DateTime startsAt
  +DateTime endsAt
  +reschedule()
  +cancel()
}
class EventParticipant {
  +RSVP status
  +int eventVersion
}
class AvailabilityWindow
Conversation "1" *-- "2..*" ConversationParticipant
Workspace "1" -- "0..*" ConversationParticipant
Conversation "1" *-- "0..*" Message
ActorContext "1" -- "0..*" Message
Message "0..*" -- "0..*" FileAsset
Conversation "1" -- "0..*" ReadState
Membership "1" -- "0..*" ReadState
Collaboration "0..1" -- "0..*" Conversation
Proposal "0..1" -- "0..*" Conversation
Workspace "1" -- "0..*" CalendarEvent
Collaboration "0..1" -- "0..*" CalendarEvent
Campaign "0..1" -- "0..*" CalendarEvent
CalendarEvent "1" *-- "0..*" EventParticipant
Workspace "1" -- "0..*" EventParticipant
Workspace "1" -- "0..*" AvailabilityWindow
```

### 07-finance
```mermaid
classDiagram
class Workspace
class Collaboration
class Agreement
class Mandate
class PaymentObligation {
  +Money amount
  +Date dueOn
  +PaymentStatus status
  +reportPayment()
}
class PaymentReport {
  +String reference
  +confirmReceipt()
  +reject()
}
class InvoiceRecord
class ClientBudget
class Plan {
  +Money monthlyPrice
  +Money annualPrice
}
class Entitlement
class Subscription
Workspace "1" -- "0..*" PaymentObligation : payer
Workspace "1" -- "0..*" PaymentObligation : payee
Collaboration "0..1" -- "0..*" PaymentObligation
Agreement "0..1" -- "0..*" PaymentObligation
Mandate "0..1" -- "0..*" PaymentObligation
PaymentObligation "1" *-- "0..*" PaymentReport
PaymentObligation "1" -- "0..*" InvoiceRecord
Mandate "1" -- "0..*" ClientBudget
Workspace "1" -- "0..*" Subscription
Plan "1" -- "0..*" Subscription
Plan "1" *-- "0..*" Entitlement
```

### 08-governance
```mermaid
classDiagram
class User
class Workspace
class PlatformAdmin
class ActorContext
class Collaboration
class CancellationRequest
class FileAsset
class Notification
class ModerationCase {
  +CaseStatus status
  +resolve()
}
class ModerationDecision
class ActivityLog
User "1" -- "0..*" Notification : recipient
Workspace "0..1" -- "0..*" Notification : context
User "1" -- "0..*" ModerationCase : reporter
Workspace "0..1" -- "0..*" ModerationCase : subject
Collaboration "0..1" -- "0..*" ModerationCase
CancellationRequest "0..1" -- "0..*" ModerationCase
ModerationCase "0..*" -- "0..*" FileAsset : evidence
ModerationCase "1" *-- "0..*" ModerationDecision
PlatformAdmin "1" -- "0..*" ModerationDecision
User "1" -- "0..*" ActivityLog
ActorContext "0..1" -- "0..*" ActivityLog
Workspace "0..1" -- "0..*" ActivityLog
```

## Class → table traceability
| Domain class or association | Physical tables |
|---|---|
| User | `users` |
| AuthIdentity / AuthToken / Session | `auth_identities`, `auth_tokens`, `sessions` |
| UserPreferences / TermsAcceptance / PlatformAdmin | `user_preferences`, `terms_acceptances`, `platform_admins` |
| Workspace; Brand / Creator / Agency | `workspaces`; `brand_profiles`, `creator_profiles`, `agency_profiles` |
| Membership / Role / Permission | `memberships`, `roles`, `permissions`, `role_permissions` |
| Invitation | `invitations` |
| Category / Language | `categories`, `workspace_categories`, `workspace_languages` |
| SocialAccount / AudienceSnapshot | `social_accounts`, `audience_snapshots` |
| PortfolioItem / RateCardEntry / SavedProfile | `portfolio_items`, `rate_cards`, `saved_profiles` |
| Mandate / MandateVersion / Permission grant | `agency_mandates`, `mandate_versions`, `mandate_permissions` |
| ClientAssignment / InvitationMandate / CreatorNetworkEntry | `client_assignments`, `invitation_mandates`, `creator_network` |
| ActorContext | `actor_contexts` |
| Campaign / Requirement / Platform / Assignment / Invite | `campaigns`, `campaign_requirements`, `campaign_platforms`, `campaign_assignments`, `campaign_invites` |
| Application | `campaign_applications` |
| Proposal / OfferVersion / OfferDeliverable / ProposalDecision | `proposals`, `proposal_versions`, `proposal_deliverables`, `proposal_decisions` |
| Collaboration / AmendmentRequest / Agreement | `collaborations`, `amendment_requests`, `agreements` |
| Deliverable / DeliverableAssignment | `deliverables`, `deliverable_assignments` |
| Submission / ContentReview / Publication | `submissions`, `content_reviews`, `publications`, `submission_files` |
| FileAsset / CollaborationFile | `files`, `collaboration_files` |
| PerformanceReport / CompletionDecision / CancellationRequest / Review | `performance_reports`, `completion_decisions`, `cancellation_requests`, `reviews` |
| Conversation / Participant / Message / ReadState | `conversations`, `conversation_participants`, `messages`, `message_attachments`, `conversation_read_states` |
| CalendarEvent / EventParticipant / AvailabilityWindow | `calendar_events`, `event_participants`, `workspace_availability` |
| PaymentObligation / PaymentReport / InvoiceRecord / ClientBudget | `payment_obligations`, `payment_reports`, `invoice_records`, `client_budget_records` |
| Notification / ModerationCase / ModerationDecision / ActivityLog | `notifications`, `moderation_cases`, `moderation_evidence`, `moderation_decisions`, `activity_logs` |
| Plan / Entitlement / Subscription | `plans`, `plan_entitlements`, `subscriptions` |
