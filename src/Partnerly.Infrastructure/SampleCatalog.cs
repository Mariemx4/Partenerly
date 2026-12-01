using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Infrastructure;

/// <summary>
/// Loads the Development fixtures (database/seed/catalog.json) through Identity and the same domain transitions as a real
/// deal. Idempotent per item: existing users, workspaces, memberships and admin grants are kept, so it also upgrades a
/// database seeded before workspaces/memberships existed. Never runs outside Development.
/// </summary>
public sealed class SampleCatalog(PartnerlyDbContext context, UserManager<IdentityUser<Guid>> users, PlatformAdminService admins, LegalVersions legal)
{
    private sealed record WorkspaceSeed(Guid Id, string Name, WorkspaceType Type, string City, string Specialty, string Bio, string Photo);
    private sealed record UserSeed(Guid Id, string Email, Guid? Workspace, string? Role);
    private sealed record AdminSeed(string Email, PlatformRole Role);
    private sealed record Brief(Guid Id, Guid OwnerId, string Title, string BriefText, decimal Budget, int DaysOpen);
    private sealed record OfferItem(string Type, string Platform, int Quantity, int DueInDays);
    private sealed record Offer(Guid Id, Guid CampaignId, Guid CreatorId, string Pitch, decimal Fee, decimal DepositPct, int RevisionLimit,
        string UsageRights, int UsageDays, int DurationDays, OfferItem[] Deliverables);
    private sealed record Message(Guid ProposalId, Guid SenderId, string Body, int HoursAgo);
    private sealed record SeedMeeting(Guid ProposalId, string Subject, int DaysAhead);
    /// <summary>An agency mandate, created and authorized through <see cref="MandateRules"/> like a real one.</summary>
    private sealed record MandateSeed(Guid AgencyId, Guid ClientId, string[] Capabilities, bool RequiresApproval, decimal? CommissionPct);
    private sealed record AssignmentSeed(string Email, Guid AgencyId, Guid ClientId);
    private sealed record Catalog(WorkspaceSeed[] Workspaces, UserSeed[] Users, AdminSeed[] PlatformAdmins,
        Brief[] Campaigns, Offer[] Proposals, Message[] Messages, SeedMeeting[] Meetings, MandateSeed[]? Mandates, AssignmentSeed[]? Assignments);

    private IPartnerlyData Db => context;

    public async Task LoadAsync(string path, string password)
    {
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var catalog = JsonSerializer.Deserialize<Catalog>(await File.ReadAllTextAsync(path), options)!;
        await using var tx = await context.Database.BeginTransactionAsync();
        // Serialize initialization when two development hosts share the same database.
        await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(73481281)");
        var now = DateTime.UtcNow;

        var userIds = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var seed in catalog.Users)
        {
            var user = await users.FindByEmailAsync(seed.Email);
            if (user == null)
            {
                user = new IdentityUser<Guid> { Id = seed.Id, Email = seed.Email, UserName = seed.Email, EmailConfirmed = true };
                var result = await users.CreateAsync(user, password);
                if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
            }
            userIds[seed.Email] = user.Id;
            // Development demo accounts have accepted the current terms, so the demo opens straight into the app.
            foreach (var (type, version) in new[] { (LegalDocuments.Terms, legal.Terms), (LegalDocuments.Privacy, legal.Privacy) })
                if (!await context.Set<TermsAcceptance>().AnyAsync(t => t.UserId == user.Id && t.DocumentType == type && t.Version == version))
                    context.Set<TermsAcceptance>().Add(new TermsAcceptance { UserId = user.Id, DocumentType = type, Version = version, AcceptedUtc = now });
        }
        await context.SaveChangesAsync();

        foreach (var seed in catalog.Workspaces)
        {
            if (await Db.Workspaces.AnyAsync(w => w.Id == seed.Id)) continue;
            var owner = catalog.Users.First(u => u.Workspace == seed.Id && u.Role == RoleCatalog.OwnerCode);
            Db.Workspaces.Add(new Workspace
            {
                Id = seed.Id, Name = seed.Name, Type = seed.Type, City = seed.City, Specialty = seed.Specialty, Bio = seed.Bio,
                Photo = seed.Photo, CreatedBy = userIds[owner.Email], CreatedUtc = now
            });
            // Demo profile details (self-reported followers, indicative rates) so Discover filters have something to filter.
            var category = seed.Specialty.StartsWith("Beauty") ? "Beauty" : seed.Specialty.Contains("photograph", StringComparison.OrdinalIgnoreCase) ? "Photography"
                : seed.Specialty.Contains("Food") ? "Food" : seed.Specialty.Contains("skincare") ? "Beauty" : "Home";
            Db.WorkspaceCategories.Add(new WorkspaceCategory { WorkspaceId = seed.Id, Category = category });
            Db.WorkspaceLanguages.AddRange(new[] { "ar", "fr" }.Select(code => new WorkspaceLanguage { WorkspaceId = seed.Id, Code = code }));
            if (seed.Type == WorkspaceType.Creator)
            {
                var handle = seed.Name.ToLowerInvariant().Replace(' ', '.');
                var followers = seed.Name.StartsWith("Lina") ? 48_200L : 12_900L;
                Db.SocialAccounts.Add(ProfileRules.Social(seed.Id, "Instagram", handle, $"https://instagram.com/{handle}", followers, null, DateOnly.FromDateTime(now), now));
                Db.RateCard.Add(ProfileRules.Rate(seed.Id, "Instagram Reel", seed.Name.StartsWith("Lina") ? 650m : 420m, now));
                Db.RateCard.Add(ProfileRules.Rate(seed.Id, "3 Instagram Stories", seed.Name.StartsWith("Lina") ? 300m : 180m, now));
            }
        }
        await context.SaveChangesAsync();

        foreach (var seed in catalog.Users.Where(u => u.Workspace != null))
        {
            var userId = userIds[seed.Email];
            if (await Db.Memberships.AnyAsync(m => m.UserId == userId && m.WorkspaceId == seed.Workspace && m.Status != MembershipStatus.Revoked)) continue;
            var type = catalog.Workspaces.Single(w => w.Id == seed.Workspace).Type;
            var role = RoleCatalog.Roles.Single(r => r.WorkspaceType == type && r.Code == seed.Role);
            Db.Memberships.Add(new Membership { Id = Guid.NewGuid(), UserId = userId, WorkspaceId = seed.Workspace!.Value, RoleId = role.Id, JoinedUtc = now });
        }
        await context.SaveChangesAsync();

        foreach (var seed in catalog.PlatformAdmins)
        {
            var userId = userIds[seed.Email];
            if (!await Db.PlatformAdmins.AnyAsync(a => a.UserId == userId && a.Active))
            {
                var granted = await admins.GrantAsync(userId, seed.Role, null);
                if (!granted.Succeeded) throw new InvalidOperationException(granted.Message);
            }
        }

        await SeedMandatesAsync(catalog, userIds, now);

        // Business fixtures load once, on a database that does not have them yet.
        if (!await Db.Campaigns.AnyAsync(c => c.Id == catalog.Campaigns[0].Id))
        {
            foreach (var brief in catalog.Campaigns)
                Db.Campaigns.Add(new Campaign
                {
                    Id = brief.Id, OwnerId = brief.OwnerId, Title = brief.Title, Brief = brief.BriefText, Budget = brief.Budget,
                    Deadline = DateOnly.FromDateTime(now).AddDays(brief.DaysOpen)
                });
            await context.SaveChangesAsync();
            // Each seeded offer is an application from the creator that the campaign owner accepted, through the same domain code.
            var today = DateOnly.FromDateTime(now);
            var accepted = new List<(Proposal Proposal, OfferVersion Version)>();
            foreach (var offer in catalog.Proposals)
            {
                var campaign = await Db.Campaigns.FindAsync(offer.CampaignId) ?? throw new InvalidDataException("Unknown campaign.");
                var terms = new OfferTerms(offer.Fee, today, today.AddDays(offer.DurationDays), offer.UsageRights, offer.UsageDays, offer.DepositPct,
                    offer.RevisionLimit, offer.Pitch, null,
                    offer.Deliverables.Select(d => new DeliverableSpec(d.Type, d.Platform, d.Quantity, today.AddDays(d.DueInDays))).ToList());
                if (terms.Validate(today) is { } invalid) throw new InvalidDataException(invalid);
                var (proposal, version) = Proposal.ApplicationFromCreator(offer.Id, campaign, offer.CreatorId, terms, null, now);
                Db.Proposals.Add(proposal);
                Db.OfferVersions.Add(version);
                accepted.Add((proposal, version));
            }
            await context.SaveChangesAsync();
            foreach (var (proposal, version) in accepted)
            {
                proposal.Accept(proposal.OwnerId, version.VersionNo, now);
                var created = AgreementFactory.Accept(proposal, version, proposal.OwnerId, null, now);
                Db.Collaborations.Add(created.Collaboration);
                Db.Agreements.Add(created.Agreement);
                Db.Deliverables.AddRange(created.Deliverables);
                Db.Obligations.AddRange(created.Obligations);
                Db.Notifications.Add(new Notification { ProposalId = proposal.Id, RecipientId = proposal.CreatorId, Kind = NotificationKinds.ProposalAccepted, Text = $"Your proposal for {proposal.Campaign.Title} was accepted." });
            }
            await context.SaveChangesAsync();
            foreach (var message in catalog.Messages)
                Db.Messages.Add(new WorkspaceMessage { ProposalId = message.ProposalId, SenderId = message.SenderId, Body = message.Body, SentUtc = now.AddHours(-message.HoursAgo) });
            foreach (var meeting in catalog.Meetings)
            {
                var collaboration = accepted.Select(a => a.Proposal).Single(p => p.Id == meeting.ProposalId);
                var date = DateOnly.FromDateTime(now).AddDays(meeting.DaysAhead);
                var (scheduled, version) = MeetingRules.Schedule(
                    await Db.Collaborations.SingleAsync(c => c.Id == collaboration.Id), collaboration.OwnerId, null,
                    new MeetingInput(meeting.Subject, date, new TimeOnly(10, 0), 45, MeetingRules.DefaultTimeZone, null, null), now);
                Db.Meetings.Add(scheduled);
                Db.MeetingVersions.Add(version);
            }
            await context.SaveChangesAsync();
        }
        await tx.CommitAsync();
    }

    /// <summary>
    /// V3 demo: Grain Collective acts for Maison Bloom and represents Ons Visuals. The agency owner proposes, the client owner
    /// authorizes (the same rules as the Access page), and the seeded account manager is assigned to Maison Bloom only.
    /// Idempotent: a pair that already has a mandate, or an existing assignment, is left as it is.
    /// </summary>
    private async Task SeedMandatesAsync(Catalog catalog, Dictionary<string, Guid> userIds, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        Guid Owner(Guid workspace) => userIds[catalog.Users.First(u => u.Workspace == workspace && u.Role == RoleCatalog.OwnerCode).Email];
        foreach (var seed in catalog.Mandates ?? [])
        {
            if (await Db.Mandates.AnyAsync(m => m.AgencyId == seed.AgencyId && m.ClientId == seed.ClientId)) continue;
            var agency = await Db.Workspaces.SingleAsync(w => w.Id == seed.AgencyId);
            var client = await Db.Workspaces.SingleAsync(w => w.Id == seed.ClientId);
            var mandate = MandateRules.Invite(agency, client, Owner(agency.Id), now);
            var version = MandateRules.Version(mandate.Id, 1, new MandateTerms(seed.Capabilities, seed.RequiresApproval, seed.CommissionPct, null, today, null,
                "Demo terms."), Owner(agency.Id), today, now);
            Db.Mandates.Add(mandate);
            Db.MandateVersions.Add(version);
            await context.SaveChangesAsync();
            Db.MandateDecisions.Add(MandateRules.Answer(mandate, version, 1, false, client.Id, Owner(client.Id), MandateAnswer.Accepted, true, now));
            await context.SaveChangesAsync();
        }
        foreach (var seed in catalog.Assignments ?? [])
        {
            var userId = userIds[seed.Email];
            var membership = await Db.Memberships.SingleAsync(m => m.UserId == userId && m.WorkspaceId == seed.AgencyId && m.Status == MembershipStatus.Active);
            var mandate = await Db.Mandates.SingleAsync(m => m.AgencyId == seed.AgencyId && m.ClientId == seed.ClientId && m.Status == MandateStatus.Active);
            if (await Db.ClientAssignments.AnyAsync(a => a.MembershipId == membership.Id && a.MandateId == mandate.Id)) continue;
            Db.ClientAssignments.Add(new ClientAssignment
                { MembershipId = membership.Id, MandateId = mandate.Id, AgencyId = seed.AgencyId, AssignedByUserId = Owner(seed.AgencyId), AssignedUtc = now });
        }
        await context.SaveChangesAsync();
    }
}
