using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>Persistence contract used by use cases. Identity and PostgreSQL configuration live in Infrastructure.</summary>
public interface IPartnerlyData
{
    DbSet<CampaignGrant> Grants { get; }
    DbSet<Profile> Profiles { get; }
    DbSet<OfferVersion> OfferVersions { get; }
    DbSet<PartnershipMeeting> Meetings { get; }
    DbSet<PartnershipReview> Reviews { get; }
    DbSet<Campaign> Campaigns { get; }
    DbSet<Proposal> Proposals { get; }
    DbSet<WorkspaceMessage> Messages { get; }
    DbSet<Notification> Notifications { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
