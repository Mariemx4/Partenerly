using Partnerly.Domain;
namespace Partnerly.Web.Models;

public sealed record Overview(Profile Profile, int Briefs, int Deals, int Unread, IReadOnlyList<Proposal> Recent);
public sealed record CampaignPage(Campaign Campaign, Profile Viewer, Proposal? OwnOffer, IReadOnlyList<Proposal> Applications);
public sealed record DealPage(Proposal Proposal, Guid Viewer, IReadOnlyList<WorkspaceMessage> Messages);
