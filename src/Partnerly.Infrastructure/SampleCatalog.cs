using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Infrastructure;

/// <summary>Loads optional local fixtures through Identity and the same domain transitions as a real deal.</summary>
public sealed class SampleCatalog(PartnerlyDbContext db, UserManager<IdentityUser<Guid>> users)
{
    private sealed record Person(Guid Id, string Email, string Name, WorkspaceKind Kind, string City, string Specialty, string Bio, string Photo);
    private sealed record Brief(Guid Id, Guid OwnerId, string Title, string BriefText, decimal Budget, int DaysOpen);
    private sealed record Offer(Guid Id, Guid CampaignId, Guid CreatorId, string Pitch, decimal Fee);
    private sealed record Message(Guid ProposalId, Guid SenderId, string Body, int HoursAgo);
    private sealed record Meeting(Guid ProposalId, string Subject, int DaysAhead);
    private sealed record Catalog(Person[] People, Brief[] Campaigns, Offer[] Proposals, Message[] Messages, Meeting[] Meetings);

    public async Task LoadAsync(string path, string password)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        // Serialize initialization when two development hosts share the same database.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(73481281)");
        var options = new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var catalog = JsonSerializer.Deserialize<Catalog>(await File.ReadAllTextAsync(path), options)!;
        if (await db.Profiles.AnyAsync(p => p.Id == catalog.People[0].Id)) return;
        foreach (var person in catalog.People)
        {
            var user = new IdentityUser<Guid> { Id = person.Id, Email = person.Email, UserName = person.Email, EmailConfirmed = true };
            var result = await users.CreateAsync(user, password);
            if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Description)));
            db.Profiles.Add(new Profile { Id = person.Id, Name = person.Name, Kind = person.Kind, City = person.City,
                Specialty = person.Specialty, Bio = person.Bio, Photo = person.Photo });
        }
        foreach (var brief in catalog.Campaigns)
            db.Campaigns.Add(new Campaign { Id = brief.Id, OwnerId = brief.OwnerId, Title = brief.Title,
                Brief = brief.BriefText, Budget = brief.Budget, Deadline = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(brief.DaysOpen) });
        await db.SaveChangesAsync();
        foreach (var offer in catalog.Proposals)
        {
            var campaign = await db.Campaigns.FindAsync(offer.CampaignId) ?? throw new InvalidDataException("Unknown campaign.");
            var proposal = new Proposal { Id = offer.Id, Campaign = campaign, CreatorId = offer.CreatorId, Pitch = offer.Pitch, Fee = offer.Fee };
            proposal.Transition(campaign.OwnerId, DealStage.Accepted, null);
            db.Proposals.Add(proposal);
            db.OfferVersions.Add(new OfferVersion { ProposalId = offer.Id, AuthorId = offer.CreatorId, Fee = offer.Fee, Scope = offer.Pitch });
            db.Notifications.Add(new Notification { ProposalId = offer.Id, RecipientId = offer.CreatorId, Text = $"Your proposal for {campaign.Title} was accepted." });
        }
        await db.SaveChangesAsync();
        var now = DateTime.UtcNow;
        foreach (var message in catalog.Messages)
            db.Messages.Add(new WorkspaceMessage { ProposalId = message.ProposalId, SenderId = message.SenderId,
                Body = message.Body, SentUtc = now.AddHours(-message.HoursAgo) });
        foreach (var meeting in catalog.Meetings)
            db.Meetings.Add(new PartnershipMeeting { ProposalId = meeting.ProposalId, Subject = meeting.Subject,
                StartsUtc = now.Date.AddDays(meeting.DaysAhead).AddHours(10) });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}
