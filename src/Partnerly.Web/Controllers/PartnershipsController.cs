using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed class PartnershipsController(PartnershipService deals) : PartnerlyController
{
    [RequirePermission(Permissions.ProposalRead)]
    public async Task<IActionResult> Index() => Show(await deals.ListAsync(Actor), View);

    [RequirePermission(Permissions.ProposalRead)]
    public async Task<IActionResult> Details(Guid id) => Show(await deals.GetAsync(Actor, id), View);

    [HttpPost, RequirePermission(Permissions.ProposalSend)]
    public async Task<IActionResult> Counter(Guid id, int revision, OfferForm form) =>
        After(await deals.CounterAsync(Actor, id, revision, new ProposalTerms(form.Pitch ?? "", form.Fee)), () => Back(id));

    /// <summary>Requires proposal.read here; the service then requires the transition's own permission.</summary>
    [HttpPost, RequirePermission(Permissions.ProposalRead)]
    public async Task<IActionResult> Change(Guid id, DealStage next, int revision, string? url) =>
        After(await deals.ChangeStageAsync(Actor, id, next, url, revision), () => Back(id));

    [HttpPost, RequirePermission(Permissions.MessageSend)]
    public async Task<IActionResult> Message(Guid id, string body) =>
        After(await deals.SendMessageAsync(Actor, id, body ?? ""), () => Back(id));

    private IActionResult Back(Guid id) => RedirectToAction(nameof(Details), new { id });
}
