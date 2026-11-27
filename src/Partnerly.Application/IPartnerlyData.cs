using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>Read-only projection of an Identity account. Identity itself stays in Infrastructure.</summary>
internal sealed class AccountRecord
{
    public Guid Id { get; init; }
    public string? Email { get; init; }
    public bool EmailConfirmed { get; init; }
}

internal interface IPartnerlyTransaction : IAsyncDisposable
{
    Task CommitAsync();
}

/// <summary>Persistence contract used by use cases. Identity and PostgreSQL configuration live in Infrastructure.</summary>
internal interface IPartnerlyData
{
    DbSet<Workspace> Workspaces { get; }
    DbSet<Membership> Memberships { get; }
    DbSet<WorkspaceRole> Roles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<Invitation> Invitations { get; }
    DbSet<PlatformAdmin> PlatformAdmins { get; }
    DbSet<CampaignGrant> Grants { get; }
    DbSet<OfferVersion> OfferVersions { get; }
    DbSet<PartnershipMeeting> Meetings { get; }
    DbSet<PartnershipReview> Reviews { get; }
    DbSet<Campaign> Campaigns { get; }
    DbSet<Proposal> Proposals { get; }
    DbSet<WorkspaceMessage> Messages { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<AuditEntry> AuditEntries { get; }
    IQueryable<AccountRecord> Accounts { get; }

    /// <summary>Starts a transaction, or joins the one already open on this unit of work.</summary>
    Task<IPartnerlyTransaction> BeginTransactionAsync();
    /// <summary>Row-locks the workspace for the rest of the transaction (serializes membership changes).</summary>
    Task LockWorkspaceAsync(Guid workspaceId);
    /// <summary>Rotates the user's security stamp so other sessions are signed out at the next validation.</summary>
    Task InvalidateSessionsAsync(Guid userId);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
