using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>Proposals: offers and counteroffers between a campaign owner and a creator.</summary>
public sealed class PartnershipsController(PartnershipService deals) : PartnerlyController
{
    /// <summary>Where a form came from, so the redirect returns there. Never a URL from the client.</summary>
    public enum Origin { Proposal, Collaboration, Messages }

    [RequirePermission(Permissions.ProposalRead)]
    public async Task<IActionResult> Index(ProposalFilter? filter)
    {
        var f = filter is { } value && Enum.IsDefined(value) ? value : ProposalFilter.All;
        ViewData["Filter"] = f;
        return Show(await deals.ListAsync(Actor, f), View);
    }

    [RequirePermission(Permissions.ProposalRead)]
    public async Task<IActionResult> Details(Guid id) => Show(await deals.GetAsync(Actor, id), View);

    /// <summary>A campaign owner sends terms to a creator (from the creator's directory profile).</summary>
    [HttpPost, RequirePermission(Permissions.ProposalSend)]
    public async Task<IActionResult> Propose(ProposeForm form)
    {
        if (!ModelState.IsValid)
            return After(Result.Invalid("Choose a campaign and enter the scope and a positive fee."), () => RedirectToAction("Details", "Discover", new { id = form.CreatorId }));
        return After(await deals.ProposeAsync(Actor, new ProposeRequest(form.CampaignId, form.CreatorId, form.Pitch ?? "", form.Fee)),
            id => RedirectToAction(nameof(Details), new { id }),
            () => RedirectToAction("Details", "Discover", new { id = form.CreatorId }));
    }

    [HttpPost, RequirePermission(Permissions.ProposalSend)]
    public async Task<IActionResult> Counter(Guid id, int revision, OfferForm form) =>
        After(await deals.CounterAsync(Actor, id, revision, new ProposalTerms(form.Pitch ?? "", form.Fee)), () => Back(id, Origin.Proposal));

    /// <summary>Requires proposal.read here; the service then requires the transition's own permission (accept, decline, withdraw, submit, complete).</summary>
    [HttpPost, RequirePermission(Permissions.ProposalRead)]
    public async Task<IActionResult> Change(Guid id, DealStage next, int revision, string? url, Origin from = Origin.Proposal) =>
        After(await deals.ChangeStageAsync(Actor, id, next, url, revision), () => Back(id, from));

    [HttpPost, RequirePermission(Permissions.MessageSend)]
    public async Task<IActionResult> Message(Guid id, string body, Origin from = Origin.Proposal) =>
        After(await deals.SendMessageAsync(Actor, id, body ?? ""), () => Back(id, from));

    private IActionResult Back(Guid id, Origin from) => from switch
    {
        Origin.Messages => RedirectToAction("Thread", "Messages", new { id }),
        Origin.Collaboration => RedirectToAction("Details", "Collaborations", new { id }),
        _ => RedirectToAction(nameof(Details), new { id })
    };
}
