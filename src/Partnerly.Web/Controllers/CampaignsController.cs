using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed class CampaignsController(CampaignService campaigns, PartnershipService deals) : PartnerlyController
{
    [RequirePermission(Permissions.CampaignRead)]
    public async Task<IActionResult> Index() => Show(await campaigns.ListAsync(Actor), View);

    [RequirePermission(Permissions.CampaignRead)]
    public async Task<IActionResult> Details(Guid id) => Show(await campaigns.GetAsync(Actor, id), View);

    [HttpGet, RequirePermission(Permissions.CampaignCreate)]
    public async Task<IActionResult> Create(Guid? client) =>
        Show(await campaigns.PrepareAsync(Actor, client), c => View(new CampaignForm { Client = c.Client, ClientName = c.ClientName }));

    [HttpPost, RequirePermission(Permissions.CampaignCreate)]
    public async Task<IActionResult> Create(CampaignForm form)
    {
        if (!ModelState.IsValid) return View(form);
        var result = await campaigns.CreateAsync(Actor, new CreateCampaignRequest(form.Client, form.Title, form.Brief, form.Budget, form.Deadline));
        if (result.Status == ResultStatus.ValidationFailed)
        {
            ModelState.AddModelError("", result.Message!);
            return View(form);
        }
        return Show(result, id => RedirectToAction(nameof(Details), new { id }));
    }

    [HttpPost, RequirePermission(Permissions.CampaignUpdate)]
    public async Task<IActionResult> Close(Guid id) =>
        After(await campaigns.CloseAsync(Actor, id), () => RedirectToAction(nameof(Details), new { id }));

    [HttpPost, RequirePermission(Permissions.ApplicationSend)]
    public async Task<IActionResult> Apply(Guid id, OfferForm form) =>
        After(await deals.ApplyAsync(Actor, id, new ProposalTerms(form.Pitch ?? "", form.Fee)),
            proposal => RedirectToAction("Details", "Partnerships", new { id = proposal }),
            () => RedirectToAction(nameof(Details), new { id }));
}
