using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>Proposals: offers and counteroffers between a campaign owner and a creator. Every version carries full terms.</summary>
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

    /// <summary>A campaign owner sends full terms to a creator (from the creator's directory profile).</summary>
    [HttpPost, RequirePermission(Permissions.ProposalSend)]
    public async Task<IActionResult> Propose(ProposeForm form)
    {
        // A form that cannot be read sends no terms: the service still answers 404 for invisible records first.
        return After(await deals.ProposeAsync(Actor, new ProposeRequest(form.CampaignId, form.CreatorId, ModelState.IsValid ? form.ToTerms() : null)),
            id => RedirectToAction(nameof(Details), new { id }),
            () => RedirectToAction("Details", "Discover", new { id = form.CreatorId }));
    }

    /// <summary>A counteroffer must name the version it answers; the service rejects a stale one with a conflict.</summary>
    [HttpPost, RequirePermission(Permissions.ProposalSend)]
    public async Task<IActionResult> Counter(Guid id, int version, int revision, OfferTermsForm form) =>
        After(await deals.CounterAsync(Actor, id, version, revision, ModelState.IsValid ? form.ToTerms() : null), () => Back(id, Origin.Proposal));

    /// <summary>Accepts the exact version shown (proposal.accept). The author of that version is refused by the domain.</summary>
    [HttpPost, RequirePermission(Permissions.ProposalAccept)]
    public async Task<IActionResult> Accept(Guid id, int version, int revision)
    {
        var result = await deals.AcceptAsync(Actor, id, version, revision);
        return After(result, () => result.Succeeded ? RedirectToAction("Details", "Collaborations", new { id }) : Back(id, Origin.Proposal));
    }

    /// <summary>Decline (proposal.accept) or withdraw (proposal.send); the service checks the transition's permission.</summary>
    [HttpPost, RequirePermission(Permissions.ProposalRead)]
    public async Task<IActionResult> Change(Guid id, DealStage next, int revision, Origin from = Origin.Proposal) =>
        After(await deals.ChangeStageAsync(Actor, id, next, revision), () => Back(id, from));

    /// <summary>The client releases (sends) or refuses an offer its agency prepared. Direct members only, re-checked in the service.</summary>
    [HttpPost, RequirePermission(Permissions.ProposalSend)]
    public async Task<IActionResult> Approve(Guid id, int version, int revision, bool approve) =>
        After(await deals.ApproveAsync(Actor, id, version, revision, approve), () => Back(id, Origin.Proposal));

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
