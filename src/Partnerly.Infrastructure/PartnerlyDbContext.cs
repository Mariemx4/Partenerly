using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Infrastructure;

public sealed class PartnerlyDbContext(DbContextOptions<PartnerlyDbContext> options)
    : IdentityDbContext<IdentityUser<Guid>, IdentityRole<Guid>, Guid>(options), IPartnerlyData
{
    public DbSet<CampaignGrant> Grants => Set<CampaignGrant>();
    public DbSet<Profile> Profiles => Set<Profile>();
    public DbSet<OfferVersion> OfferVersions => Set<OfferVersion>();
    public DbSet<PartnershipMeeting> Meetings => Set<PartnershipMeeting>();
    public DbSet<PartnershipReview> Reviews => Set<PartnershipReview>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<Proposal> Proposals => Set<Proposal>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<WorkspaceMessage> Messages => Set<WorkspaceMessage>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        // One owner per workspace in this release. Never accept this key from a form.
        model.Entity<Profile>().HasOne<IdentityUser<Guid>>().WithOne().HasForeignKey<Profile>(x => x.Id);
        model.Entity<Profile>().Property(x => x.Kind).HasConversion<string>();
        model.Entity<CampaignGrant>().HasIndex(g => new { g.OwnerId, g.DelegateId }).IsUnique();
        model.Entity<CampaignGrant>().Property(g => g.Kind).HasConversion<string>();
        model.Entity<Campaign>().Property(x => x.Budget).HasPrecision(12, 3);
        model.Entity<Campaign>().HasIndex(x => new { x.IsOpen, x.Deadline });
        var proposal = model.Entity<Proposal>();
        proposal.Property(x => x.Transfer).HasConversion<string>();
        model.Entity<OfferVersion>().HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
        model.Entity<OfferVersion>().HasOne<Profile>().WithMany().HasForeignKey(x => x.AuthorId);
        model.Entity<OfferVersion>().Property(x => x.Fee).HasPrecision(12, 3);
        model.Entity<PartnershipReview>().HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
        model.Entity<PartnershipReview>().HasOne<Profile>().WithMany().HasForeignKey(x => x.SubjectId);
        model.Entity<PartnershipReview>().HasIndex(x => new { x.ProposalId, x.AuthorId }).IsUnique();
        proposal.Property(x => x.Stage).HasConversion<string>();
        proposal.Property(x => x.Fee).HasPrecision(12, 3);
        proposal.Property(x => x.Revision).IsConcurrencyToken();
        proposal.HasIndex(x => new { x.CampaignId, x.CreatorId }).IsUnique();
        model.Entity<WorkspaceMessage>().HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
        model.Entity<Notification>().HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId);
        model.Entity<Notification>().HasOne<Profile>().WithMany().HasForeignKey(x => x.RecipientId);
        model.Entity<Notification>().HasIndex(x => new { x.RecipientId, x.CreatedUtc });
    }
}
