using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>Read-only projection of an Identity account. Identity itself stays in Infrastructure.</summary>
internal sealed class AccountRecord
{
    public Guid Id { get; init; }
    public string? Email { get; init; }
    public bool EmailConfirmed { get; init; }
    public bool TwoFactorEnabled { get; init; }
}

internal interface IPartnerlyTransaction : IAsyncDisposable
{
    Task CommitAsync();
}

/// <summary>Persistence contract used by use cases. Identity and PostgreSQL configuration live in Infrastructure.</summary>
internal interface IPartnerlyData
{
    DbSet<Workspace> Workspaces { get; }
    DbSet<UserAccessState> UserAccessStates { get; }
    DbSet<GovernanceDecision> GovernanceDecisions { get; }
    Task LockPlatformAsync();
    DbSet<Membership> Memberships { get; }
    DbSet<WorkspaceRole> Roles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<Invitation> Invitations { get; }
    DbSet<PlatformAdmin> PlatformAdmins { get; }
    DbSet<CampaignGrant> Grants { get; }
    DbSet<Mandate> Mandates { get; }
    DbSet<MandateVersion> MandateVersions { get; }
    DbSet<MandatePermission> MandatePermissions { get; }
    DbSet<MandateDecision> MandateDecisions { get; }
    DbSet<ClientAssignment> ClientAssignments { get; }
    DbSet<InvitationMandate> InvitationMandates { get; }
    DbSet<AgencyFee> AgencyFees { get; }
    DbSet<AgencyFeeReport> AgencyFeeReports { get; }
    DbSet<AgencyFeeDecision> AgencyFeeDecisions { get; }
    DbSet<AgencyFeeDispute> AgencyFeeDisputes { get; }
    DbSet<AgencyFeeDisputeResolution> AgencyFeeDisputeResolutions { get; }
    DbSet<ClientDetails> ClientDetails { get; }
    DbSet<CreatorNetworkEntry> CreatorNetwork { get; }
    DbSet<OfferVersion> OfferVersions { get; }
    DbSet<OfferDeliverable> OfferDeliverables { get; }
    DbSet<OfferApproval> OfferApprovals { get; }
    DbSet<Collaboration> Collaborations { get; }
    DbSet<Agreement> Agreements { get; }
    DbSet<Deliverable> Deliverables { get; }
    DbSet<PaymentObligation> Obligations { get; }
    DbSet<PaymentReport> PaymentReports { get; }
    DbSet<PaymentReportDecision> PaymentDecisions { get; }
    DbSet<PaymentDispute> PaymentDisputes { get; }
    DbSet<PaymentDisputeResolution> DisputeResolutions { get; }
    DbSet<Submission> Submissions { get; }
    DbSet<ContentReview> ContentReviews { get; }
    DbSet<Publication> Publications { get; }
    DbSet<PerformanceReport> PerformanceReports { get; }
    DbSet<StoredFile> Files { get; }
    DbSet<CollaborationFile> CollaborationFiles { get; }
    DbSet<SubmissionFile> SubmissionFiles { get; }
    DbSet<CompletionDecision> CompletionDecisions { get; }
    DbSet<CancellationRequest> CancellationRequests { get; }
    DbSet<CancellationDecision> CancellationDecisions { get; }
    DbSet<Meeting> Meetings { get; }
    DbSet<MeetingVersion> MeetingVersions { get; }
    DbSet<MeetingRsvp> MeetingRsvps { get; }
    DbSet<PartnershipReview> Reviews { get; }
    DbSet<Campaign> Campaigns { get; }
    DbSet<Proposal> Proposals { get; }
    DbSet<WorkspaceMessage> Messages { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<WorkspaceCategory> WorkspaceCategories { get; }
    DbSet<WorkspaceLanguage> WorkspaceLanguages { get; }
    DbSet<SocialAccount> SocialAccounts { get; }
    DbSet<PortfolioItem> PortfolioItems { get; }
    DbSet<RateCardItem> RateCard { get; }
    DbSet<SavedProfile> SavedProfiles { get; }
    DbSet<UserPreference> UserPreferences { get; }
    DbSet<NotificationRead> NotificationReads { get; }
    DbSet<EmailOutboxItem> EmailOutbox { get; }
    DbSet<AuditEntry> AuditEntries { get; }
    DbSet<TermsAcceptance> TermsAcceptances { get; }
    DbSet<Plan> Plans { get; }
    DbSet<PlanEntitlement> PlanEntitlements { get; }
    DbSet<Subscription> Subscriptions { get; }
    DbSet<DataExport> DataExports { get; }
    DbSet<ModerationCase> ModerationCases { get; }
    DbSet<ModerationEvidence> ModerationEvidence { get; }
    DbSet<ModerationNote> ModerationNotes { get; }
    DbSet<ModerationDecision> ModerationDecisions { get; }
    IQueryable<AccountRecord> Accounts { get; }

    /// <summary>Starts a transaction, or joins the one already open on this unit of work.</summary>
    Task<IPartnerlyTransaction> BeginTransactionAsync();
    /// <summary>Row-locks the workspace for the rest of the transaction (serializes membership changes).</summary>
    Task LockWorkspaceAsync(Guid workspaceId);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    /// <summary>True while a caller's transaction is open (work that must run after commit waits for it).</summary>
    bool HasOpenTransaction { get; }
    /// <summary>Removes a profile entry (never used for history tables, which reject DELETE in the database).</summary>
    Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry Remove(object entity);
}
