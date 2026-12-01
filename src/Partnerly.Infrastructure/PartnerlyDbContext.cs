using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Infrastructure;

/// <summary>
/// EF Core + Identity store. Business tables are reachable only through <see cref="IPartnerlyData"/> (explicit
/// implementation), so the web layer cannot query them by accident.
/// </summary>
public sealed class PartnerlyDbContext(DbContextOptions<PartnerlyDbContext> options)
    : IdentityDbContext<IdentityUser<Guid>, IdentityRole<Guid>, Guid>(options), IPartnerlyData
{
    DbSet<Workspace> IPartnerlyData.Workspaces => Set<Workspace>();
    DbSet<UserAccessState> IPartnerlyData.UserAccessStates => Set<UserAccessState>();
    DbSet<GovernanceDecision> IPartnerlyData.GovernanceDecisions => Set<GovernanceDecision>();
    Task IPartnerlyData.LockPlatformAsync() => Database.ExecuteSqlRawAsync("SELECT 1 FROM \"PlatformAdmins\" ORDER BY \"UserId\" FOR UPDATE");
    DbSet<Membership> IPartnerlyData.Memberships => Set<Membership>();
    DbSet<WorkspaceRole> IPartnerlyData.Roles => Set<WorkspaceRole>();
    DbSet<Permission> IPartnerlyData.Permissions => Set<Permission>();
    DbSet<Invitation> IPartnerlyData.Invitations => Set<Invitation>();
    DbSet<PlatformAdmin> IPartnerlyData.PlatformAdmins => Set<PlatformAdmin>();
    DbSet<CampaignGrant> IPartnerlyData.Grants => Set<CampaignGrant>();
    DbSet<Mandate> IPartnerlyData.Mandates => Set<Mandate>();
    DbSet<MandateVersion> IPartnerlyData.MandateVersions => Set<MandateVersion>();
    DbSet<MandatePermission> IPartnerlyData.MandatePermissions => Set<MandatePermission>();
    DbSet<MandateDecision> IPartnerlyData.MandateDecisions => Set<MandateDecision>();
    DbSet<ClientAssignment> IPartnerlyData.ClientAssignments => Set<ClientAssignment>();
    DbSet<InvitationMandate> IPartnerlyData.InvitationMandates => Set<InvitationMandate>();
    DbSet<AgencyFee> IPartnerlyData.AgencyFees => Set<AgencyFee>();
    DbSet<AgencyFeeReport> IPartnerlyData.AgencyFeeReports => Set<AgencyFeeReport>();
    DbSet<AgencyFeeDecision> IPartnerlyData.AgencyFeeDecisions => Set<AgencyFeeDecision>();
    DbSet<AgencyFeeDispute> IPartnerlyData.AgencyFeeDisputes => Set<AgencyFeeDispute>();
    DbSet<AgencyFeeDisputeResolution> IPartnerlyData.AgencyFeeDisputeResolutions => Set<AgencyFeeDisputeResolution>();
    DbSet<ClientDetails> IPartnerlyData.ClientDetails => Set<ClientDetails>();
    DbSet<CreatorNetworkEntry> IPartnerlyData.CreatorNetwork => Set<CreatorNetworkEntry>();
    DbSet<OfferVersion> IPartnerlyData.OfferVersions => Set<OfferVersion>();
    DbSet<OfferDeliverable> IPartnerlyData.OfferDeliverables => Set<OfferDeliverable>();
    DbSet<OfferApproval> IPartnerlyData.OfferApprovals => Set<OfferApproval>();
    DbSet<Collaboration> IPartnerlyData.Collaborations => Set<Collaboration>();
    DbSet<Agreement> IPartnerlyData.Agreements => Set<Agreement>();
    DbSet<Deliverable> IPartnerlyData.Deliverables => Set<Deliverable>();
    DbSet<PaymentObligation> IPartnerlyData.Obligations => Set<PaymentObligation>();
    DbSet<PaymentReport> IPartnerlyData.PaymentReports => Set<PaymentReport>();
    DbSet<PaymentReportDecision> IPartnerlyData.PaymentDecisions => Set<PaymentReportDecision>();
    DbSet<PaymentDispute> IPartnerlyData.PaymentDisputes => Set<PaymentDispute>();
    DbSet<PaymentDisputeResolution> IPartnerlyData.DisputeResolutions => Set<PaymentDisputeResolution>();
    DbSet<Submission> IPartnerlyData.Submissions => Set<Submission>();
    DbSet<ContentReview> IPartnerlyData.ContentReviews => Set<ContentReview>();
    DbSet<Publication> IPartnerlyData.Publications => Set<Publication>();
    DbSet<PerformanceReport> IPartnerlyData.PerformanceReports => Set<PerformanceReport>();
    DbSet<StoredFile> IPartnerlyData.Files => Set<StoredFile>();
    DbSet<CollaborationFile> IPartnerlyData.CollaborationFiles => Set<CollaborationFile>();
    DbSet<SubmissionFile> IPartnerlyData.SubmissionFiles => Set<SubmissionFile>();
    DbSet<CompletionDecision> IPartnerlyData.CompletionDecisions => Set<CompletionDecision>();
    DbSet<CancellationRequest> IPartnerlyData.CancellationRequests => Set<CancellationRequest>();
    DbSet<CancellationDecision> IPartnerlyData.CancellationDecisions => Set<CancellationDecision>();
    DbSet<Meeting> IPartnerlyData.Meetings => Set<Meeting>();
    DbSet<MeetingVersion> IPartnerlyData.MeetingVersions => Set<MeetingVersion>();
    DbSet<MeetingRsvp> IPartnerlyData.MeetingRsvps => Set<MeetingRsvp>();
    DbSet<PartnershipReview> IPartnerlyData.Reviews => Set<PartnershipReview>();
    DbSet<Campaign> IPartnerlyData.Campaigns => Set<Campaign>();
    DbSet<Proposal> IPartnerlyData.Proposals => Set<Proposal>();
    DbSet<Notification> IPartnerlyData.Notifications => Set<Notification>();
    DbSet<NotificationRead> IPartnerlyData.NotificationReads => Set<NotificationRead>();
    DbSet<EmailOutboxItem> IPartnerlyData.EmailOutbox => Set<EmailOutboxItem>();

    /// <summary>
    /// V4b E3 transactional outbox: every notification added in this unit of work gets an email job in the same commit,
    /// whichever service wrote it. Recipients and preferences are decided later by the sender, at send time.
    /// </summary>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        foreach (var added in ChangeTracker.Entries<Notification>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList())
            if (!ChangeTracker.Entries<EmailOutboxItem>().Any(o => o.Entity.Notification == added))
                Set<EmailOutboxItem>().Add(new EmailOutboxItem { Notification = added, CreatedUtc = added.CreatedUtc, NextAttemptUtc = DateTime.UnixEpoch });
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
    DbSet<WorkspaceCategory> IPartnerlyData.WorkspaceCategories => Set<WorkspaceCategory>();
    DbSet<WorkspaceLanguage> IPartnerlyData.WorkspaceLanguages => Set<WorkspaceLanguage>();
    DbSet<SocialAccount> IPartnerlyData.SocialAccounts => Set<SocialAccount>();
    DbSet<PortfolioItem> IPartnerlyData.PortfolioItems => Set<PortfolioItem>();
    DbSet<RateCardItem> IPartnerlyData.RateCard => Set<RateCardItem>();
    DbSet<SavedProfile> IPartnerlyData.SavedProfiles => Set<SavedProfile>();
    DbSet<UserPreference> IPartnerlyData.UserPreferences => Set<UserPreference>();
    DbSet<WorkspaceMessage> IPartnerlyData.Messages => Set<WorkspaceMessage>();
    DbSet<AuditEntry> IPartnerlyData.AuditEntries => Set<AuditEntry>();
    DbSet<TermsAcceptance> IPartnerlyData.TermsAcceptances => Set<TermsAcceptance>();
    DbSet<Plan> IPartnerlyData.Plans => Set<Plan>();
    DbSet<PlanEntitlement> IPartnerlyData.PlanEntitlements => Set<PlanEntitlement>();
    DbSet<Subscription> IPartnerlyData.Subscriptions => Set<Subscription>();
    DbSet<DataExport> IPartnerlyData.DataExports => Set<DataExport>();
    DbSet<ModerationCase> IPartnerlyData.ModerationCases => Set<ModerationCase>();
    DbSet<ModerationEvidence> IPartnerlyData.ModerationEvidence => Set<ModerationEvidence>();
    DbSet<ModerationNote> IPartnerlyData.ModerationNotes => Set<ModerationNote>();
    DbSet<ModerationDecision> IPartnerlyData.ModerationDecisions => Set<ModerationDecision>();
    IQueryable<AccountRecord> IPartnerlyData.Accounts => Users.AsNoTracking()
        .Select(u => new AccountRecord { Id = u.Id, Email = u.Email, EmailConfirmed = u.EmailConfirmed, TwoFactorEnabled = u.TwoFactorEnabled });

    bool IPartnerlyData.HasOpenTransaction => Database.CurrentTransaction != null;

    async Task<IPartnerlyTransaction> IPartnerlyData.BeginTransactionAsync() =>
        Database.CurrentTransaction != null ? new JoinedTransaction() : new OwnedTransaction(await Database.BeginTransactionAsync());

    Task IPartnerlyData.LockWorkspaceAsync(Guid workspaceId) =>
        Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Workspaces\" WHERE \"Id\" = {workspaceId} FOR UPDATE");

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        model.Entity<UserAccessState>(u =>
        {
            u.ToTable("UserAccessStates");
            u.HasKey(x => x.UserId);
            u.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            u.Property(x => x.Revision).IsConcurrencyToken();
        });
        model.Entity<GovernanceDecision>(d =>
        {
            d.ToTable("GovernanceDecisions");
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.SubjectUserId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.Action).HasMaxLength(64);
            d.Property(x => x.Reason).HasMaxLength(1000);
        });
        model.Entity<Workspace>().Property(w => w.Verification).HasConversion(Snake<VerificationStatus>()).HasMaxLength(24);
        model.Entity<Workspace>().Property(w => w.GovernanceRevision).IsConcurrencyToken();
        ConfigureAccess(model);
        // Table names predate the explicit IPartnerlyData sets; keep them stable.
        model.Entity<CampaignGrant>().ToTable("Grants");
        model.Entity<OfferVersion>().ToTable("OfferVersions");
        model.Entity<PartnershipReview>().ToTable("Reviews");
        model.Entity<Campaign>().ToTable("Campaigns");
        model.Entity<Proposal>().ToTable("Proposals");
        model.Entity<Notification>().ToTable("Notifications");
        model.Entity<WorkspaceMessage>().ToTable("Messages");

        model.Entity<CampaignGrant>(g =>
        {
            g.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
            g.HasOne(x => x.Delegate).WithMany().HasForeignKey(x => x.DelegateId);
            g.HasIndex(x => new { x.OwnerId, x.DelegateId }).IsUnique();
            g.Property(x => x.Kind).HasConversion<string>();
        });
        model.Entity<Mandate>(m =>
        {
            m.ToTable("Mandates", t => t.HasCheckConstraint("CK_Mandates_NotSelf", "\"AgencyId\" <> \"ClientId\""));
            m.HasOne(x => x.Agency).WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<MandateVersion>().WithMany().HasForeignKey(x => x.ActiveVersionId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.RevokedByUserId).OnDelete(DeleteBehavior.Restrict);
            m.Property(x => x.Status).HasConversion(Snake<MandateStatus>()).HasMaxLength(16);
            m.Property(x => x.ClientType).HasConversion(Lower<WorkspaceType>()).HasMaxLength(16);
            // Accepting, declining, requesting changes and revoking never overwrite each other.
            m.Property(x => x.Revision).IsConcurrencyToken();
            // One open mandate per agency/client pair, and at most one active agency per client (secure default).
            m.HasIndex(x => new { x.AgencyId, x.ClientId }).IsUnique().HasFilter("\"Status\" IN ('pending','active')").HasDatabaseName("UX_Mandates_OpenPair");
            m.HasIndex(x => x.ClientId).IsUnique().HasFilter("\"Status\" = 'active'").HasDatabaseName("UX_Mandates_ActiveClient");
        });
        model.Entity<MandateVersion>(v =>
        {
            v.ToTable("MandateVersions", t =>
            {
                t.HasCheckConstraint("CK_MandateVersions_Commission", "\"CommissionPct\" IS NULL OR (\"CommissionPct\" >= 0 AND \"CommissionPct\" <= 100)");
                t.HasCheckConstraint("CK_MandateVersions_Fee", "\"ServiceFee\" IS NULL OR \"ServiceFee\" >= 0");
                t.HasCheckConstraint("CK_MandateVersions_Dates", "\"EndsUtc\" IS NULL OR \"EndsUtc\" > \"StartsUtc\"");
            });
            v.HasOne<Mandate>().WithMany().HasForeignKey(x => x.MandateId);
            v.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ProposedByUserId).OnDelete(DeleteBehavior.Restrict);
            v.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.VersionId);
            v.Property(x => x.CommissionPct).HasPrecision(5, 2);
            v.Property(x => x.ServiceFee).HasPrecision(12, 3);
            Currency(v.Property(x => x.Currency));
            v.Property(x => x.Note).HasMaxLength(MandateVersion.NoteMax);
            v.HasIndex(x => new { x.MandateId, x.VersionNo }).IsUnique();
        });
        model.Entity<MandatePermission>(p =>
        {
            p.ToTable("MandatePermissions");
            p.HasKey(x => new { x.VersionId, x.PermissionCode });
            p.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionCode).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ClientDetails>(d =>
        {
            d.ToTable("ClientDetails", t =>
            {
                t.HasCheckConstraint("CK_ClientDetails_Budget", "\"Budget\" IS NULL OR \"Budget\" >= 0");
                t.HasCheckConstraint("CK_ClientDetails_Fee", "\"AgencyFee\" IS NULL OR \"AgencyFee\" >= 0");
            });
            d.HasKey(x => new { x.AgencyId, x.ClientId });
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.AgencyId);
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<Membership>().WithMany().HasForeignKey(x => x.AccountManagerMembershipId).OnDelete(DeleteBehavior.SetNull);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.ContactEmail).HasMaxLength(ClientDetails.EmailMax);
            d.Property(x => x.Budget).HasPrecision(12, 3);
            d.Property(x => x.AgencyFee).HasPrecision(12, 3);
            Currency(d.Property(x => x.Currency));
            d.Property(x => x.Revision).IsConcurrencyToken();
        });
        model.Entity<CreatorNetworkEntry>(n =>
        {
            n.ToTable("CreatorNetwork");
            n.HasKey(x => new { x.AgencyId, x.CreatorId });
            n.HasOne<Workspace>().WithMany().HasForeignKey(x => x.AgencyId);
            n.HasOne<Workspace>().WithMany().HasForeignKey(x => x.CreatorId).OnDelete(DeleteBehavior.Restrict);
            n.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.AddedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ClientAssignment>(a =>
        {
            a.ToTable("ClientAssignments");
            a.HasKey(x => new { x.MembershipId, x.MandateId });
            a.HasOne<Membership>().WithMany().HasForeignKey(x => x.MembershipId);
            a.HasOne<Mandate>().WithMany().HasForeignKey(x => x.MandateId);
            a.HasOne<Workspace>().WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.AssignedByUserId).OnDelete(DeleteBehavior.Restrict);
            a.HasIndex(x => new { x.MandateId, x.Active });
        });
        model.Entity<AgencyFee>(f =>
        {
            f.ToTable("AgencyFees", t =>
            {
                t.HasCheckConstraint("CK_AgencyFees_Amount", "\"Amount\" > 0");
                t.HasCheckConstraint("CK_AgencyFees_Parties", "\"AgencyId\" <> \"ClientId\"");
            });
            f.HasOne<Workspace>().WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Restrict);
            f.HasOne<Workspace>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
            f.HasOne<Mandate>().WithMany().HasForeignKey(x => x.MandateId).OnDelete(DeleteBehavior.Restrict);
            f.HasOne<MandateVersion>().WithMany().HasForeignKey(x => x.MandateVersionId).OnDelete(DeleteBehavior.Restrict);
            f.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            f.Property(x => x.Title).HasMaxLength(AgencyFee.TitleMax);
            f.Property(x => x.Amount).HasPrecision(12, 3);
            Currency(f.Property(x => x.Currency));
            f.Property(x => x.Kind).HasConversion(Snake<AgencyFeeKind>()).HasMaxLength(16);
            f.Property(x => x.Status).HasConversion(Snake<AgencyFeeStatus>()).HasMaxLength(16);
            f.Property(x => x.Revision).IsConcurrencyToken();
            f.HasIndex(x => new { x.AgencyId, x.MandateId });
            f.HasIndex(x => new { x.ClientId, x.DueOn });
        });
        model.Entity<AgencyFeeReport>(r =>
        {
            r.ToTable("AgencyFeeReports");
            r.HasOne<AgencyFee>().WithMany().HasForeignKey(x => x.FeeId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.ReportedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ReportedByUserId).OnDelete(DeleteBehavior.Restrict);
            r.Property(x => x.Method).HasConversion(Snake<PaymentMethod>()).HasMaxLength(16);
            r.Property(x => x.Reference).HasMaxLength(PaymentReport.ReferenceMax);
            r.Property(x => x.Note).HasMaxLength(PaymentReport.NoteMax);
            r.HasIndex(x => new { x.FeeId, x.CreatedUtc });
        });
        model.Entity<AgencyFeeDecision>(d =>
        {
            d.ToTable("AgencyFeeDecisions", t => t.HasCheckConstraint("CK_AgencyFeeDecisions_Reason",
                "\"Decision\" = 'confirmed' OR (\"Reason\" IS NOT NULL AND length(trim(\"Reason\")) > 0)"));
            // The report id is the key: a report is answered once, so a confirm racing a reject cannot both win.
            d.HasKey(x => x.ReportId);
            d.HasOne<AgencyFeeReport>().WithOne().HasForeignKey<AgencyFeeDecision>(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.DecidedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.Decision).HasConversion(Snake<PaymentDecision>()).HasMaxLength(16);
            d.Property(x => x.Reason).HasMaxLength(PaymentDispute.ReasonMax);
        });
        model.Entity<AgencyFeeDispute>(d =>
        {
            d.ToTable("AgencyFeeDisputes");
            d.HasOne<AgencyFee>().WithMany().HasForeignKey(x => x.FeeId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.OpenedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.OpenedByUserId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.Reason).HasMaxLength(PaymentDispute.ReasonMax);
            d.Property(x => x.OpenedFrom).HasConversion(Snake<AgencyFeeStatus>()).HasMaxLength(16);
            d.HasIndex(x => new { x.FeeId, x.CreatedUtc });
        });
        model.Entity<AgencyFeeDisputeResolution>(r =>
        {
            r.ToTable("AgencyFeeDisputeResolutions", t => t.HasCheckConstraint("CK_AgencyFeeDisputeResolutions_Moderated", ModeratedCheck));
            r.HasKey(x => x.DisputeId);
            r.HasOne<AgencyFeeDispute>().WithOne().HasForeignKey<AgencyFeeDisputeResolution>(x => x.DisputeId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.ResolvedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ResolvedByUserId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<ModerationCase>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<AgencyFeeReport>().WithMany().HasForeignKey(x => x.AcceptedReportId).OnDelete(DeleteBehavior.Restrict);
            r.Property(x => x.Outcome).HasConversion(Snake<DisputeOutcome>()).HasMaxLength(24);
            r.Property(x => x.Note).HasMaxLength(PaymentDispute.ReasonMax);
            r.Ignore(x => x.Moderated);
        });
        model.Entity<InvitationMandate>(i =>
        {
            i.ToTable("InvitationMandates");
            i.HasKey(x => new { x.InvitationId, x.MandateId });
            i.HasOne<Invitation>().WithMany().HasForeignKey(x => x.InvitationId);
            i.HasOne<Mandate>().WithMany().HasForeignKey(x => x.MandateId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<OfferApproval>(a =>
        {
            a.ToTable("OfferApprovals");
            a.HasKey(x => x.VersionId);
            a.HasOne<OfferVersion>().WithOne().HasForeignKey<OfferApproval>(x => x.VersionId);
            a.HasOne<Workspace>().WithMany().HasForeignKey(x => x.DecidedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<MandateDecision>(d =>
        {
            d.ToTable("MandateDecisions");
            // The version id is the key: a version is answered once, so two simultaneous answers cannot both win.
            d.HasKey(x => x.VersionId);
            d.HasOne<MandateVersion>().WithOne().HasForeignKey<MandateDecision>(x => x.VersionId);
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.DecidedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.Answer).HasConversion(Snake<MandateAnswer>()).HasMaxLength(16);
        });
        model.Entity<Campaign>(c =>
        {
            c.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId);
            c.Property(x => x.Budget).HasPrecision(12, 3);
            Currency(c.Property(x => x.Currency));
            c.HasIndex(x => new { x.IsOpen, x.Deadline });
            c.HasIndex(x => new { x.OwnerId, x.IsDraft });
            // The owner's team can edit, publish and close concurrently; Revision rejects stale writes.
            c.Property(x => x.Revision).IsConcurrencyToken();
        });
        model.Entity<OfferVersion>(o =>
        {
            o.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
            o.HasOne<Workspace>().WithMany().HasForeignKey(x => x.AuthorId);
            o.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
            o.Property(x => x.Fee).HasPrecision(12, 3);
            o.Property(x => x.DepositPct).HasPrecision(5, 2);
            o.Property(x => x.UsageRights).HasMaxLength(OfferTerms.UsageMax);
            Currency(o.Property(x => x.Currency));
            o.HasIndex(x => new { x.ProposalId, x.VersionNo }).IsUnique();
            o.HasMany(x => x.Deliverables).WithOne().HasForeignKey(x => x.OfferVersionId);
            o.ToTable(t =>
            {
                t.HasCheckConstraint("CK_OfferVersions_Fee", "\"Fee\" >= 0");
                t.HasCheckConstraint("CK_OfferVersions_Deposit", "\"DepositPct\" BETWEEN 0 AND 100");
                t.HasCheckConstraint("CK_OfferVersions_Dates", "\"EndsOn\" >= \"StartsOn\"");
                t.HasCheckConstraint("CK_OfferVersions_Revisions", "\"RevisionLimit\" >= 0");
            });
        });
        model.Entity<OfferDeliverable>(d =>
        {
            d.ToTable("OfferDeliverables", t => t.HasCheckConstraint("CK_OfferDeliverables_Quantity", "\"Quantity\" > 0"));
            d.Property(x => x.Type).HasMaxLength(32);
            d.Property(x => x.Platform).HasMaxLength(32);
            d.Property(x => x.Description).HasMaxLength(OfferTerms.DescriptionMax);
            d.HasIndex(x => new { x.OfferVersionId, x.Position }).IsUnique();
        });
        model.Entity<Collaboration>(c =>
        {
            c.ToTable("Collaborations");
            // Shares the id of the initial proposal: one collaboration per accepted negotiation.
            c.HasOne(x => x.Proposal).WithOne().HasForeignKey<Collaboration>(x => x.Id);
            c.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
            c.HasOne(x => x.Creator).WithMany().HasForeignKey(x => x.CreatorId).OnDelete(DeleteBehavior.Restrict);
            c.Property(x => x.Status).HasConversion(Snake<CollaborationStatus>()).HasMaxLength(16);
            c.Property(x => x.Revision).IsConcurrencyToken();
            c.HasIndex(x => new { x.OwnerId, x.Status });
            c.HasIndex(x => new { x.CreatorId, x.Status });
        });
        model.Entity<Agreement>(a =>
        {
            a.ToTable("Agreements");
            a.HasOne<Collaboration>().WithMany().HasForeignKey(x => x.CollaborationId);
            a.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne(x => x.Version).WithMany().HasForeignKey(x => x.OfferVersionId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne<Workspace>().WithMany().HasForeignKey(x => x.AcceptedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.AcceptedByUserId).OnDelete(DeleteBehavior.Restrict);
            // An exact version is accepted at most once, and a collaboration has one agreement per revision.
            a.HasIndex(x => x.OfferVersionId).IsUnique();
            a.HasIndex(x => x.ProposalId).IsUnique();
            a.HasIndex(x => new { x.CollaborationId, x.RevisionNo }).IsUnique();
        });
        model.Entity<Deliverable>(d =>
        {
            d.ToTable("Deliverables", t => t.HasCheckConstraint("CK_Deliverables_Quantity", "\"Quantity\" > 0"));
            d.HasOne(x => x.Collaboration).WithMany().HasForeignKey(x => x.CollaborationId);
            d.HasOne<Agreement>().WithMany().HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<OfferDeliverable>().WithMany().HasForeignKey(x => x.SourceSpecId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.Type).HasMaxLength(32);
            d.Property(x => x.Platform).HasMaxLength(32);
            d.Property(x => x.Description).HasMaxLength(OfferTerms.DescriptionMax);
            d.Property(x => x.Status).HasConversion(Snake<DeliverableStatus>()).HasMaxLength(24);
            d.Property(x => x.Revision).IsConcurrencyToken();
            d.HasIndex(x => new { x.CollaborationId, x.DueOn });
        });
        model.Entity<Submission>(s =>
        {
            s.ToTable("Submissions", t => t.HasCheckConstraint("CK_Submissions_Version", "\"VersionNo\" > 0"));
            s.HasOne<Deliverable>().WithMany().HasForeignKey(x => x.DeliverableId);
            s.HasOne<Workspace>().WithMany().HasForeignKey(x => x.SubmittedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            s.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.SubmittedByUserId).OnDelete(DeleteBehavior.Restrict);
            s.Property(x => x.Link).HasMaxLength(ContentRules.LinkMax);
            s.Property(x => x.Note).HasMaxLength(ContentRules.NoteMax);
            s.HasIndex(x => new { x.DeliverableId, x.VersionNo }).IsUnique();
        });
        model.Entity<ContentReview>(r =>
        {
            r.ToTable("ContentReviews", t => t.HasCheckConstraint("CK_ContentReviews_Feedback",
                "\"Decision\" <> 'changes_requested' OR length(trim(coalesce(\"Feedback\", ''))) > 0"));
            r.HasOne<Submission>().WithOne().HasForeignKey<ContentReview>(x => x.SubmissionId);
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.ReviewerWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ReviewerUserId).OnDelete(DeleteBehavior.Restrict);
            r.Property(x => x.Decision).HasConversion(Snake<ReviewDecision>()).HasMaxLength(24);
            r.Property(x => x.Feedback).HasMaxLength(ContentRules.FeedbackMax);
        });
        model.Entity<Publication>(p =>
        {
            p.ToTable("Publications");
            p.HasOne<Deliverable>().WithMany().HasForeignKey(x => x.DeliverableId);
            p.HasOne<Submission>().WithMany().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Restrict);
            p.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ByUserId).OnDelete(DeleteBehavior.Restrict);
            p.Property(x => x.Url).HasMaxLength(ContentRules.LinkMax);
            p.HasIndex(x => new { x.DeliverableId, x.CreatedUtc });
        });
        model.Entity<PerformanceReport>(r =>
        {
            r.ToTable("PerformanceReports", t =>
            {
                foreach (var column in new[] { "Views", "Reach", "Likes", "Comments", "Saves", "Clicks" })
                    t.HasCheckConstraint($"CK_PerformanceReports_{column}", $"\"{column}\" IS NULL OR \"{column}\" >= 0");
            });
            r.HasOne<Deliverable>().WithMany().HasForeignKey(x => x.DeliverableId);
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ByUserId).OnDelete(DeleteBehavior.Restrict);
            r.HasIndex(x => new { x.DeliverableId, x.VersionNo }).IsUnique();
        });
        model.Entity<StoredFile>(f =>
        {
            f.ToTable("Files", t => t.HasCheckConstraint("CK_Files_Size", "\"SizeBytes\" > 0"));
            f.HasOne<Workspace>().WithMany().HasForeignKey(x => x.OwnerWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            f.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
            f.Property(x => x.StorageKey).HasMaxLength(32);
            f.HasIndex(x => x.StorageKey).IsUnique();
            f.Property(x => x.FileName).HasMaxLength(FileRules.NameMax);
            f.Property(x => x.Kind).HasConversion(Snake<FileKind>()).HasMaxLength(16);
            f.Property(x => x.ContentType).HasMaxLength(64);
            f.Property(x => x.Sha256).HasMaxLength(64).IsFixedLength();
            f.Property(x => x.ScanStatus).HasMaxLength(16);
            f.HasIndex(x => x.UploadedByUserId);
        });
        model.Entity<TermsAcceptance>(t =>
        {
            t.ToTable("TermsAcceptances", c => c.HasCheckConstraint("CK_TermsAcceptances_Document", "\"DocumentType\" IN ('terms','privacy')"));
            t.HasKey(x => new { x.UserId, x.DocumentType, x.Version });
            t.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            t.Property(x => x.DocumentType).HasMaxLength(16);
            t.Property(x => x.Version).HasMaxLength(LegalDocuments.VersionMax);
            t.Property(x => x.IpAddress).HasMaxLength(64);
        });
        model.Entity<Plan>(p =>
        {
            p.ToTable("Plans", t =>
            {
                t.HasCheckConstraint("CK_Plans_Prices", "\"MonthlyPrice\" >= 0 AND \"AnnualPrice\" >= 0");
                t.HasCheckConstraint("CK_Plans_Version", "\"VersionNo\" > 0");
                t.HasCheckConstraint("CK_Plans_InternalNeverPublished", "NOT (\"IsInternal\" AND \"IsPublished\")");
            });
            p.Property(x => x.WorkspaceType).HasConversion(Lower<WorkspaceType>()).HasMaxLength(16);
            p.Property(x => x.Code).HasMaxLength(40);
            p.Property(x => x.Name).HasMaxLength(80);
            p.Property(x => x.MonthlyPrice).HasPrecision(14, 3);
            p.Property(x => x.AnnualPrice).HasPrecision(14, 3);
            Currency(p.Property(x => x.Currency));
            p.HasIndex(x => new { x.Code, x.VersionNo }).IsUnique();
            p.HasMany(x => x.Entitlements).WithOne().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
            // The internal Launch plans: every workspace's plan until pricing is approved. No entitlements = no limits.
            p.HasData(
                new Plan { Id = PlanFeatures.LaunchBrand, WorkspaceType = WorkspaceType.Brand, Code = "launch-brand", Name = "Launch", IsInternal = true },
                new Plan { Id = PlanFeatures.LaunchCreator, WorkspaceType = WorkspaceType.Creator, Code = "launch-creator", Name = "Launch", IsInternal = true },
                new Plan { Id = PlanFeatures.LaunchAgency, WorkspaceType = WorkspaceType.Agency, Code = "launch-agency", Name = "Launch", IsInternal = true });
        });
        model.Entity<PlanEntitlement>(e =>
        {
            e.ToTable("PlanEntitlements", t => t.HasCheckConstraint("CK_PlanEntitlements_Limit", "\"LimitValue\" IS NULL OR \"LimitValue\" >= 0"));
            e.HasKey(x => new { x.PlanId, x.FeatureCode });
            e.Property(x => x.FeatureCode).HasMaxLength(40);
        });
        model.Entity<Subscription>(s =>
        {
            s.ToTable("Subscriptions", t => t.HasCheckConstraint("CK_Subscriptions_Dates", "\"EndsUtc\" IS NULL OR \"EndsUtc\" > \"StartsUtc\""));
            s.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
            s.HasOne<Plan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
            s.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            s.Property(x => x.Status).HasConversion(Snake<SubscriptionStatus>()).HasMaxLength(16);
            s.Property(x => x.BillingCycle).HasConversion(Lower<BillingCycle>()).HasMaxLength(16);
            s.HasIndex(x => new { x.WorkspaceId, x.StartsUtc });
        });
        model.Entity<DataExport>(e =>
        {
            e.ToTable("DataExports");
            e.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.StorageKey).HasMaxLength(32);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsFixedLength();
            e.HasIndex(x => new { x.UserId, x.CreatedUtc });
        });
        model.Entity<CollaborationFile>(f =>
        {
            f.ToTable("CollaborationFiles");
            f.HasKey(x => new { x.CollaborationId, x.FileId });
            f.HasOne<Collaboration>().WithMany().HasForeignKey(x => x.CollaborationId);
            f.HasOne(x => x.File).WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
            f.HasOne<Workspace>().WithMany().HasForeignKey(x => x.SharedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<SubmissionFile>(f =>
        {
            f.ToTable("SubmissionFiles");
            f.HasKey(x => new { x.SubmissionId, x.FileId });
            f.HasOne<Submission>().WithMany().HasForeignKey(x => x.SubmissionId);
            f.HasOne(x => x.File).WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<PaymentObligation>(o =>
        {
            o.ToTable("PaymentObligations", t =>
            {
                t.HasCheckConstraint("CK_PaymentObligations_Amount", "\"Amount\" > 0");
                t.HasCheckConstraint("CK_PaymentObligations_Parties", "\"PayerId\" <> \"PayeeId\"");
            });
            o.HasOne(x => x.Collaboration).WithMany().HasForeignKey(x => x.CollaborationId);
            o.HasOne<Agreement>().WithMany().HasForeignKey(x => x.AgreementId).OnDelete(DeleteBehavior.Restrict);
            o.HasOne<Workspace>().WithMany().HasForeignKey(x => x.PayerId).OnDelete(DeleteBehavior.Restrict);
            o.HasOne<Workspace>().WithMany().HasForeignKey(x => x.PayeeId).OnDelete(DeleteBehavior.Restrict);
            o.Property(x => x.Amount).HasPrecision(12, 3);
            Currency(o.Property(x => x.Currency));
            o.Property(x => x.Kind).HasConversion(Snake<ObligationKind>()).HasMaxLength(16);
            o.Property(x => x.Status).HasConversion(Snake<ObligationStatus>()).HasMaxLength(16);
            o.Property(x => x.Revision).IsConcurrencyToken();
            o.HasIndex(x => new { x.AgreementId, x.Kind }).IsUnique();
            o.HasIndex(x => new { x.PayerId, x.Status });
            o.HasIndex(x => new { x.PayeeId, x.Status });
        });
        model.Entity<PaymentReport>(r =>
        {
            r.ToTable("PaymentReports");
            r.HasOne<PaymentObligation>().WithMany().HasForeignKey(x => x.ObligationId);
            r.HasOne(x => x.ProofFile).WithMany().HasForeignKey(x => x.ProofFileId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.ReportedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ReportedByUserId).OnDelete(DeleteBehavior.Restrict);
            r.Property(x => x.Method).HasConversion(Snake<PaymentMethod>()).HasMaxLength(16);
            r.Property(x => x.Reference).HasMaxLength(PaymentReport.ReferenceMax);
            r.Property(x => x.Note).HasMaxLength(PaymentReport.NoteMax);
            r.HasIndex(x => new { x.ObligationId, x.CreatedUtc });
        });
        model.Entity<PaymentReportDecision>(d =>
        {
            d.ToTable("PaymentReportDecisions", t => t.HasCheckConstraint("CK_PaymentReportDecisions_Reason",
                "\"Decision\" = 'confirmed' OR (\"Reason\" IS NOT NULL AND length(trim(\"Reason\")) > 0)"));
            // The report id is the key: a report is answered exactly once, so a confirm racing a reject cannot both win.
            d.HasKey(x => x.ReportId);
            d.HasOne<PaymentReport>().WithOne().HasForeignKey<PaymentReportDecision>(x => x.ReportId);
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.DecidedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.Decision).HasConversion(Snake<PaymentDecision>()).HasMaxLength(16);
            d.Property(x => x.Reason).HasMaxLength(PaymentDispute.ReasonMax);
        });
        model.Entity<PaymentDispute>(d =>
        {
            d.ToTable("PaymentDisputes");
            d.HasOne<PaymentObligation>().WithMany().HasForeignKey(x => x.ObligationId);
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.OpenedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.OpenedByUserId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.Reason).HasMaxLength(PaymentDispute.ReasonMax);
            d.Property(x => x.OpenedFrom).HasConversion(Snake<ObligationStatus>()).HasMaxLength(16);
            d.HasIndex(x => new { x.ObligationId, x.CreatedUtc });
        });
        model.Entity<PaymentDisputeResolution>(r =>
        {
            // A party resolution names the workspace; a moderated one names the case and a recorded reason, never a workspace.
            r.ToTable("PaymentDisputeResolutions", t => t.HasCheckConstraint("CK_PaymentDisputeResolutions_Moderated", ModeratedCheck));
            r.HasKey(x => x.DisputeId);
            r.HasOne<PaymentDispute>().WithOne().HasForeignKey<PaymentDisputeResolution>(x => x.DisputeId);
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.ResolvedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ResolvedByUserId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<ModerationCase>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<PaymentReport>().WithMany().HasForeignKey(x => x.AcceptedReportId).OnDelete(DeleteBehavior.Restrict);
            r.Property(x => x.Outcome).HasConversion(Snake<DisputeOutcome>()).HasMaxLength(24);
            r.Property(x => x.Note).HasMaxLength(PaymentDispute.ReasonMax);
            r.Ignore(x => x.Moderated);
        });
        model.Entity<PartnershipReview>(r =>
        {
            r.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
            r.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId);
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.SubjectId);
            r.HasIndex(x => new { x.ProposalId, x.AuthorId }).IsUnique();
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ByUserId).OnDelete(DeleteBehavior.Restrict);
            r.Property(x => x.Comment).HasMaxLength(CompletionRules.ReviewMax);
            r.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Reviews_NoSelfReview", "\"AuthorId\" <> \"SubjectId\"");
                t.HasCheckConstraint("CK_Reviews_Stars", "\"Stars\" BETWEEN 1 AND 5");
            });
        });
        model.Entity<CompletionDecision>(d =>
        {
            d.ToTable("CompletionDecisions");
            d.HasKey(x => new { x.CollaborationId, x.PartyWorkspaceId });
            d.HasOne<Collaboration>().WithMany().HasForeignKey(x => x.CollaborationId);
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.PartyWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<CancellationRequest>(r =>
        {
            r.ToTable("CancellationRequests");
            r.HasOne<Collaboration>().WithMany().HasForeignKey(x => x.CollaborationId);
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.RequestedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
            r.Property(x => x.Reason).HasMaxLength(CompletionRules.ReasonMax);
            r.HasIndex(x => new { x.CollaborationId, x.CreatedUtc });
        });
        model.Entity<CancellationDecision>(d =>
        {
            d.ToTable("CancellationDecisions");
            d.HasKey(x => x.RequestId);
            d.HasOne<CancellationRequest>().WithOne().HasForeignKey<CancellationDecision>(x => x.RequestId);
            d.HasOne<Workspace>().WithMany().HasForeignKey(x => x.DecidedByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.Answer).HasConversion(Snake<CancellationAnswer>()).HasMaxLength(16);
        });
        model.Entity<Proposal>(p =>
        {
            p.HasOne(x => x.Creator).WithMany().HasForeignKey(x => x.CreatorId);
            p.Property(x => x.Stage).HasConversion<string>();
            p.Property(x => x.Fee).HasPrecision(12, 3);
            Currency(p.Property(x => x.Currency));
            // Both parties decide on the same row (counteroffer, accept, decline); Revision rejects stale writes, so of two
            // simultaneous decisions exactly one wins.
            p.Property(x => x.Revision).IsConcurrencyToken();
            p.HasIndex(x => new { x.CampaignId, x.CreatorId }).IsUnique();
        });
        model.Entity<Meeting>(m =>
        {
            m.ToTable("Meetings", t => t.HasCheckConstraint("CK_Meetings_Times", "\"EndsUtc\" > \"StartsUtc\""));
            m.HasOne(x => x.Collaboration).WithMany().HasForeignKey(x => x.CollaborationId);
            m.HasOne<Workspace>().WithMany().HasForeignKey(x => x.OrganizerWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<Workspace>().WithMany().HasForeignKey(x => x.CancelledByWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.OrganizerUserId).OnDelete(DeleteBehavior.Restrict);
            m.Property(x => x.Title).HasMaxLength(MeetingRules.TitleMax);
            m.Property(x => x.TimeZone).HasMaxLength(40);
            m.Property(x => x.CancelReason).HasMaxLength(MeetingRules.ReasonMax);
            m.Property(x => x.Status).HasConversion(Snake<MeetingStatus>()).HasMaxLength(16);
            // Reschedules, answers and cancellations of the same meeting never overwrite each other.
            m.Property(x => x.Revision).IsConcurrencyToken();
            m.HasIndex(x => new { x.CollaborationId, x.StartsUtc });
        });
        model.Entity<MeetingVersion>(v =>
        {
            v.ToTable("MeetingVersions", t => t.HasCheckConstraint("CK_MeetingVersions_Duration", "\"DurationMinutes\" > 0"));
            v.HasKey(x => new { x.MeetingId, x.VersionNo });
            v.HasOne<Meeting>().WithMany().HasForeignKey(x => x.MeetingId);
            v.HasOne<Workspace>().WithMany().HasForeignKey(x => x.AuthorWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            v.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
            v.Property(x => x.Title).HasMaxLength(MeetingRules.TitleMax);
            v.Property(x => x.TimeZone).HasMaxLength(40);
            v.Property(x => x.Link).HasMaxLength(ContentRules.LinkMax);
            v.Property(x => x.Agenda).HasMaxLength(MeetingRules.AgendaMax);
        });
        model.Entity<MeetingRsvp>(r =>
        {
            r.ToTable("MeetingRsvps");
            // One answer per party per version: an old version's answer is history, a new version needs a new one.
            r.HasKey(x => new { x.MeetingId, x.VersionNo, x.WorkspaceId });
            r.HasOne<MeetingVersion>().WithMany().HasForeignKey(x => new { x.MeetingId, x.VersionNo });
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Restrict);
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            r.Property(x => x.Response).HasConversion(Snake<RsvpResponse>()).HasMaxLength(16);
        });
        model.Entity<WorkspaceMessage>(m =>
        {
            m.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
            m.HasOne(x => x.Sender).WithMany().HasForeignKey(x => x.SenderId);
        });
        model.Entity<Notification>(n =>
        {
            n.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
            n.HasOne<Workspace>().WithMany().HasForeignKey(x => x.RecipientId);
            n.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.RecipientUserId).OnDelete(DeleteBehavior.Restrict);
            n.HasIndex(x => new { x.RecipientId, x.CreatedUtc });
            n.Property(x => x.Kind).HasMaxLength(40);
            n.Property(x => x.Text).HasMaxLength(Notification.TextMax);
        });
        ConfigureModeration(model);
        model.Entity<EmailOutboxItem>(o =>
        {
            o.ToTable("EmailOutbox");
            o.HasOne(x => x.Notification).WithMany().HasForeignKey(x => x.NotificationId);
            o.HasIndex(x => x.NotificationId).IsUnique();
            o.Property(x => x.Status).HasConversion(Snake<OutboxStatus>()).HasMaxLength(16);
            o.Property(x => x.LastError).HasMaxLength(200);
            o.HasIndex(x => new { x.Status, x.NextAttemptUtc });
        });
        model.Entity<NotificationRead>(r =>
        {
            r.ToTable("NotificationReads");
            // Read state is per user: one row per (notification, user); a colleague reading it changes nothing for you.
            r.HasKey(x => new { x.NotificationId, x.UserId });
            r.HasOne<Notification>().WithMany().HasForeignKey(x => x.NotificationId);
            r.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UserId);
        });
        model.Entity<AuditEntry>(a =>
        {
            a.ToTable("AuditEntries");
            a.Property(x => x.Action).HasMaxLength(64);
            a.Property(x => x.EntityType).HasMaxLength(64);
            a.Property(x => x.EntityId).HasMaxLength(64);
            a.Property(x => x.IpAddress).HasMaxLength(64);
            a.Property(x => x.Details).HasMaxLength(500);
            a.HasIndex(x => new { x.WorkspaceId, x.OccurredUtc });
            a.HasIndex(x => new { x.UserId, x.OccurredUtc });
        });
    }

    private static void ConfigureAccess(ModelBuilder model)
    {
        model.Entity<Workspace>(w =>
        {
            w.ToTable("Workspaces");
            w.Property(x => x.Type).HasConversion(Lower<WorkspaceType>()).HasMaxLength(16);
            w.Property(x => x.Status).HasConversion(Lower<WorkspaceStatus>()).HasMaxLength(16);
            w.Property(x => x.Name).HasMaxLength(Workspace.NameMax);
            w.Property(x => x.City).HasMaxLength(Workspace.CityMax);
            w.Property(x => x.Specialty).HasMaxLength(Workspace.SpecialtyMax);
            w.Property(x => x.Bio).HasMaxLength(Workspace.BioMax);
            w.Property(x => x.Photo).HasMaxLength(300);
            w.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
            w.HasIndex(x => new { x.Listed, x.HiddenByModerator });
            w.Property(x => x.ContactEmail).HasMaxLength(Workspace.EmailMax);
            w.Property(x => x.ShowRates).HasDefaultValue(true);
            w.HasOne<StoredFile>().WithMany().HasForeignKey(x => x.AvatarFileId).OnDelete(DeleteBehavior.Restrict);
            w.HasOne<StoredFile>().WithMany().HasForeignKey(x => x.CoverFileId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<WorkspaceCategory>(c =>
        {
            c.ToTable("WorkspaceCategories");
            c.HasKey(x => new { x.WorkspaceId, x.Category });
            c.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
            c.Property(x => x.Category).HasMaxLength(40);
            c.HasIndex(x => x.Category);
        });
        model.Entity<WorkspaceLanguage>(l =>
        {
            l.ToTable("WorkspaceLanguages");
            l.HasKey(x => new { x.WorkspaceId, x.Code });
            l.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
            l.Property(x => x.Code).HasMaxLength(8);
        });
        model.Entity<SocialAccount>(s =>
        {
            s.ToTable("SocialAccounts", t => t.HasCheckConstraint("CK_SocialAccounts_Followers", "\"Followers\" IS NULL OR \"Followers\" >= 0"));
            s.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
            s.Property(x => x.Platform).HasMaxLength(20);
            s.Property(x => x.Handle).HasMaxLength(SocialAccount.HandleMax);
            s.Property(x => x.Url).HasMaxLength(ContentRules.LinkMax);
            s.HasIndex(x => new { x.WorkspaceId, x.Platform, x.Handle }).IsUnique();
        });
        model.Entity<PortfolioItem>(p =>
        {
            p.ToTable("PortfolioItems");
            p.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
            p.HasOne<StoredFile>().WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
            p.Property(x => x.Title).HasMaxLength(PortfolioItem.TitleMax);
            p.Property(x => x.Description).HasMaxLength(PortfolioItem.DescriptionMax);
            p.Property(x => x.ExternalUrl).HasMaxLength(ContentRules.LinkMax);
            p.HasIndex(x => new { x.WorkspaceId, x.SortOrder });
        });
        model.Entity<RateCardItem>(r =>
        {
            r.ToTable("RateCardItems", t => t.HasCheckConstraint("CK_RateCardItems_Amount", "\"Amount\" > 0"));
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
            r.Property(x => x.Service).HasMaxLength(RateCardItem.ServiceMax);
            r.Property(x => x.Amount).HasPrecision(12, 3);
            Currency(r.Property(x => x.Currency));
        });
        model.Entity<SavedProfile>(s =>
        {
            s.ToTable("SavedProfiles", t => t.HasCheckConstraint("CK_SavedProfiles_NotSelf", "\"WorkspaceId\" <> \"SavedWorkspaceId\""));
            s.HasKey(x => new { x.WorkspaceId, x.SavedWorkspaceId });
            s.HasOne<Workspace>().WithMany().HasForeignKey(x => x.WorkspaceId);
            s.HasOne<Workspace>().WithMany().HasForeignKey(x => x.SavedWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            s.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.SavedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<UserPreference>(u =>
        {
            u.ToTable("UserPreferences");
            u.HasKey(x => x.UserId);
            u.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UserId);
        });
        model.Entity<Permission>(p =>
        {
            p.ToTable("Permissions");
            p.HasKey(x => x.Code);
            p.Property(x => x.Code).HasMaxLength(64);
            p.Property(x => x.Description).HasMaxLength(200);
            p.HasData(RoleCatalog.Permissions.Select(x => new Permission { Code = x.Code, Description = x.Description }));
        });
        model.Entity<WorkspaceRole>(r =>
        {
            r.ToTable("Roles");
            r.Property(x => x.WorkspaceType).HasConversion(Lower<WorkspaceType>()).HasMaxLength(16);
            r.Property(x => x.Code).HasMaxLength(64);
            r.Property(x => x.Name).HasMaxLength(80);
            r.HasIndex(x => new { x.WorkspaceType, x.Code }).IsUnique();
            r.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.RoleId);
            r.HasData(RoleCatalog.Roles.Select(x => new WorkspaceRole { Id = x.Id, WorkspaceType = x.WorkspaceType, Code = x.Code, Name = x.Name }));
        });
        model.Entity<RolePermission>(rp =>
        {
            rp.ToTable("RolePermissions");
            rp.HasKey(x => new { x.RoleId, x.PermissionCode });
            rp.Property(x => x.PermissionCode).HasMaxLength(64);
            rp.HasOne<Permission>().WithMany().HasForeignKey(x => x.PermissionCode);
            rp.HasData(RoleCatalog.Roles.SelectMany(r => r.Permissions.Select(p => new RolePermission { RoleId = r.Id, PermissionCode = p })));
        });
        model.Entity<Membership>(m =>
        {
            m.ToTable("Memberships");
            m.Property(x => x.Status).HasConversion(Lower<MembershipStatus>()).HasMaxLength(16);
            m.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.UserId);
            m.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId);
            m.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.InvitedBy).OnDelete(DeleteBehavior.SetNull);
            // One live (invited or active) membership per user and workspace; revoked rows stay as history.
            m.HasIndex(x => new { x.UserId, x.WorkspaceId }).IsUnique().HasFilter("\"Status\" <> 'revoked'");
            m.HasIndex(x => new { x.WorkspaceId, x.Status });
            m.ToTable(t => t.HasCheckConstraint("CK_Memberships_RevokedUtc", "\"Status\" <> 'revoked' OR \"RevokedUtc\" IS NOT NULL"));
        });
        model.Entity<Invitation>(i =>
        {
            i.ToTable("Invitations");
            i.Property(x => x.Status).HasConversion(Lower<InvitationStatus>()).HasMaxLength(16);
            i.Property(x => x.Email).HasMaxLength(256);
            i.Property(x => x.TokenHash).HasMaxLength(64);
            i.HasIndex(x => x.TokenHash).IsUnique();
            i.HasIndex(x => new { x.WorkspaceId, x.Email, x.Status });
            i.HasOne(x => x.Workspace).WithMany().HasForeignKey(x => x.WorkspaceId);
            i.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            i.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.InvitedByUserId).OnDelete(DeleteBehavior.Restrict);
            i.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.AcceptedBy).OnDelete(DeleteBehavior.Restrict);
            i.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Invitations_Expiry", "\"ExpiresUtc\" > \"CreatedUtc\"");
                t.HasCheckConstraint("CK_Invitations_Accepted", "\"Status\" <> 'accepted' OR (\"AcceptedBy\" IS NOT NULL AND \"AcceptedUtc\" IS NOT NULL)");
            });
        });
        model.Entity<PlatformAdmin>(a =>
        {
            a.ToTable("PlatformAdmins");
            a.HasKey(x => x.UserId);
            a.Property(x => x.Role).HasConversion(Lower<PlatformRole>()).HasMaxLength(16);
            a.HasOne<IdentityUser<Guid>>().WithOne().HasForeignKey<PlatformAdmin>(x => x.UserId);
            a.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.GrantedBy).OnDelete(DeleteBehavior.SetNull);
        });
    }

    /// <summary>Party resolutions name a workspace; moderated ones name a case and carry a reason; "paid" names the accepted report.</summary>
    private const string ModeratedCheck =
        "(\"Outcome\" IN ('received','withdrawn') AND \"ResolvedByWorkspaceId\" IS NOT NULL AND \"CaseId\" IS NULL) OR " +
        "(\"Outcome\" IN ('moderated_paid','moderated_pending') AND \"ResolvedByWorkspaceId\" IS NULL AND \"CaseId\" IS NOT NULL " +
        "AND \"Note\" IS NOT NULL AND length(trim(\"Note\")) >= 10 AND (\"Outcome\" = 'moderated_pending' OR \"AcceptedReportId\" IS NOT NULL))";

    /// <summary>V4a: moderation cases with private evidence, staff notes and decisions (append-only except the case's status).</summary>
    private static void ConfigureModeration(ModelBuilder model)
    {
        model.Entity<ModerationCase>(c =>
        {
            c.ToTable("ModerationCases", t => t.HasCheckConstraint("CK_ModerationCases_Subject",
                "\"SubjectWorkspaceId\" IS NOT NULL OR \"SubjectId\" IS NOT NULL"));
            c.HasOne<Workspace>().WithMany().HasForeignKey(x => x.SubjectWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            c.HasOne<Workspace>().WithMany().HasForeignKey(x => x.ReporterWorkspaceId).OnDelete(DeleteBehavior.Restrict);
            c.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.ReporterUserId).OnDelete(DeleteBehavior.Restrict);
            c.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.AssigneeUserId).OnDelete(DeleteBehavior.Restrict);
            c.Property(x => x.Kind).HasConversion(Snake<CaseKind>()).HasMaxLength(32);
            c.Property(x => x.Category).HasConversion(Snake<ReportCategory>()).HasMaxLength(32);
            c.Property(x => x.Status).HasConversion(Snake<CaseStatus>()).HasMaxLength(16);
            c.Property(x => x.Detail).HasMaxLength(ModerationCase.DetailMax);
            c.Property(x => x.SubjectType).HasMaxLength(40);
            c.Property(x => x.SubjectId).HasMaxLength(64);
            c.Property(x => x.SubjectLabel).HasMaxLength(ModerationCase.SubjectLabelMax);
            c.Property(x => x.Revision).IsConcurrencyToken();
            c.HasIndex(x => new { x.Status, x.Kind, x.CreatedUtc });
            c.HasIndex(x => new { x.ReporterUserId, x.CreatedUtc });
            // A dispute is escalated once: one case per (kind, record).
            c.HasIndex(x => new { x.Kind, x.SubjectType, x.SubjectId }).IsUnique()
                .HasFilter("\"Kind\" IN ('payment_dispute','agency_fee_dispute')").HasDatabaseName("UX_ModerationCases_Dispute");
        });
        model.Entity<ModerationEvidence>(e =>
        {
            e.ToTable("ModerationEvidence");
            e.HasKey(x => new { x.CaseId, x.FileId });
            e.HasOne<ModerationCase>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.File).WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.AddedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<ModerationNote>(n =>
        {
            n.ToTable("ModerationNotes");
            n.HasOne<ModerationCase>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
            n.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
            n.Property(x => x.Text).HasMaxLength(ModerationCase.NoteMax);
            n.HasIndex(x => new { x.CaseId, x.CreatedUtc });
        });
        model.Entity<ModerationDecision>(d =>
        {
            d.ToTable("ModerationDecisions");
            d.HasOne<ModerationCase>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
            d.HasOne<IdentityUser<Guid>>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Restrict);
            d.Property(x => x.Outcome).HasConversion(Snake<CaseOutcome>()).HasMaxLength(24);
            d.Property(x => x.Reason).HasMaxLength(ModerationCase.ReasonMax);
            d.HasIndex(x => new { x.CaseId, x.CreatedUtc });
        });
    }

    private static void Currency(PropertyBuilder<string> property) =>
        property.HasMaxLength(3).IsFixedLength().HasDefaultValue(Money.DefaultCurrency);

    private static ValueConverter<T, string> Lower<T>() where T : struct, Enum =>
        new(v => v.ToString().ToLowerInvariant(), v => Enum.Parse<T>(v, true));

    /// <summary>Enum ↔ snake_case text, as in the data dictionary ("InProgress" ↔ "in_progress").</summary>
    private static ValueConverter<T, string> Snake<T>() where T : struct, Enum =>
        new(v => ToSnake(v.ToString()), v => Enum.Parse<T>(v.Replace("_", ""), true));

    private static string ToSnake(string name) =>
        string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    private sealed class OwnedTransaction(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx) : IPartnerlyTransaction
    {
        public Task CommitAsync() => tx.CommitAsync();
        public ValueTask DisposeAsync() => tx.DisposeAsync();
    }

    private sealed class JoinedTransaction : IPartnerlyTransaction
    {
        public Task CommitAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
