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
    DbSet<Membership> IPartnerlyData.Memberships => Set<Membership>();
    DbSet<WorkspaceRole> IPartnerlyData.Roles => Set<WorkspaceRole>();
    DbSet<Permission> IPartnerlyData.Permissions => Set<Permission>();
    DbSet<Invitation> IPartnerlyData.Invitations => Set<Invitation>();
    DbSet<PlatformAdmin> IPartnerlyData.PlatformAdmins => Set<PlatformAdmin>();
    DbSet<CampaignGrant> IPartnerlyData.Grants => Set<CampaignGrant>();
    DbSet<OfferVersion> IPartnerlyData.OfferVersions => Set<OfferVersion>();
    DbSet<PartnershipMeeting> IPartnerlyData.Meetings => Set<PartnershipMeeting>();
    DbSet<PartnershipReview> IPartnerlyData.Reviews => Set<PartnershipReview>();
    DbSet<Campaign> IPartnerlyData.Campaigns => Set<Campaign>();
    DbSet<Proposal> IPartnerlyData.Proposals => Set<Proposal>();
    DbSet<Notification> IPartnerlyData.Notifications => Set<Notification>();
    DbSet<WorkspaceMessage> IPartnerlyData.Messages => Set<WorkspaceMessage>();
    DbSet<AuditEntry> IPartnerlyData.AuditEntries => Set<AuditEntry>();
    IQueryable<AccountRecord> IPartnerlyData.Accounts => Users.AsNoTracking()
        .Select(u => new AccountRecord { Id = u.Id, Email = u.Email, EmailConfirmed = u.EmailConfirmed });

    async Task<IPartnerlyTransaction> IPartnerlyData.BeginTransactionAsync() =>
        Database.CurrentTransaction != null ? new JoinedTransaction() : new OwnedTransaction(await Database.BeginTransactionAsync());

    Task IPartnerlyData.LockWorkspaceAsync(Guid workspaceId) =>
        Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Workspaces\" WHERE \"Id\" = {workspaceId} FOR UPDATE");

    Task IPartnerlyData.InvalidateSessionsAsync(Guid userId) => Users.Where(u => u.Id == userId)
        .ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, Guid.NewGuid().ToString("N").ToUpperInvariant()));

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        ConfigureAccess(model);
        // Table names predate the explicit IPartnerlyData sets; keep them stable.
        model.Entity<CampaignGrant>().ToTable("Grants");
        model.Entity<OfferVersion>().ToTable("OfferVersions");
        model.Entity<PartnershipMeeting>().ToTable("Meetings");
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
            o.Property(x => x.Fee).HasPrecision(12, 3);
            Currency(o.Property(x => x.Currency));
        });
        model.Entity<PartnershipReview>(r =>
        {
            r.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
            r.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId);
            r.HasOne<Workspace>().WithMany().HasForeignKey(x => x.SubjectId);
            r.HasIndex(x => new { x.ProposalId, x.AuthorId }).IsUnique();
        });
        model.Entity<Proposal>(p =>
        {
            p.HasOne(x => x.Creator).WithMany().HasForeignKey(x => x.CreatorId);
            p.Property(x => x.Transfer).HasConversion<string>();
            p.Property(x => x.Stage).HasConversion<string>();
            p.Property(x => x.Fee).HasPrecision(12, 3);
            Currency(p.Property(x => x.Currency));
            // Both parties edit the same row (terms, stage, transfer); Revision rejects stale writes.
            p.Property(x => x.Revision).IsConcurrencyToken();
            p.HasIndex(x => new { x.CampaignId, x.CreatorId }).IsUnique();
        });
        model.Entity<PartnershipMeeting>().HasOne(x => x.Proposal).WithMany().HasForeignKey(x => x.ProposalId);
        model.Entity<WorkspaceMessage>(m =>
        {
            m.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
            m.HasOne(x => x.Sender).WithMany().HasForeignKey(x => x.SenderId);
        });
        model.Entity<Notification>(n =>
        {
            n.HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
            n.HasOne<Workspace>().WithMany().HasForeignKey(x => x.RecipientId);
            n.HasIndex(x => new { x.RecipientId, x.CreatedUtc });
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

    private static void Currency(PropertyBuilder<string> property) =>
        property.HasMaxLength(3).IsFixedLength().HasDefaultValue(Money.DefaultCurrency);

    private static ValueConverter<T, string> Lower<T>() where T : struct, Enum =>
        new(v => v.ToString().ToLowerInvariant(), v => Enum.Parse<T>(v, true));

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
