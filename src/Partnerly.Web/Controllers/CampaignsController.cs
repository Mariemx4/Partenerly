using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed class CampaignsController(CampaignService campaigns, PartnershipService deals) : PartnerlyController
{
    /// <summary>Brands and agencies see their own campaigns (drafts included); creators see open opportunities.</summary>
    [RequirePermission(Permissions.CampaignRead)]
    public async Task<IActionResult> Index(CampaignScope? scope, CampaignStatus? status)
    {
        var resolved = scope ?? (Actor.WorkspaceType == WorkspaceType.Creator ? CampaignScope.Open : CampaignScope.Mine);
        return Show(await campaigns.ListAsync(Actor, resolved, status), View);
    }

    [RequirePermission(Permissions.CampaignRead)]
    public async Task<IActionResult> Details(Guid id, string? tab) =>
        Show(await campaigns.GetAsync(Actor, id), c =>
        {
            ViewData["Tab"] = tab == "applications" && c.IsOwner ? "applications" : "overview";
            return View(c);
        });

    [HttpGet, RequirePermission(Permissions.CampaignCreate)]
    public async Task<IActionResult> Create(Guid? client) =>
        Show(await campaigns.PrepareAsync(Actor, client), c => View(new CampaignForm { Client = c.Client, ClientName = c.ClientName }));

    [HttpPost, RequirePermission(Permissions.CampaignCreate)]
    public async Task<IActionResult> Create(CampaignForm form)
    {
        if (!ModelState.IsValid) return View(form);
        var result = await campaigns.CreateAsync(Actor,
            new CreateCampaignRequest(form.Client, form.Title, form.Brief, form.Budget, form.Deadline, form.Publish));
        if (result.Status == ResultStatus.ValidationFailed)
        {
            ModelState.AddModelError("", result.Message!);
            return View(form);
        }
        return After(result, id => RedirectToAction(nameof(Details), new { id }), () => RedirectToAction(nameof(Index)));
    }

    [HttpGet, RequirePermission(Permissions.CampaignUpdate)]
    public async Task<IActionResult> Edit(Guid id)
    {
        var result = await campaigns.GetForEditAsync(Actor, id);
        if (result.Status == ResultStatus.ValidationFailed) return After(Result.Invalid(result.Message!), () => RedirectToAction(nameof(Details), new { id }));
        return Show(result, c =>
        {
            ViewData["Revision"] = c.Revision;
            ViewData["Id"] = c.Id;
            return View(new CampaignEditForm { Title = c.Title, Brief = c.Brief, Budget = c.Budget, Deadline = c.Deadline });
        });
    }

    /// <summary>The revision from the form must match the stored one; a stale form returns a conflict message.</summary>
    [HttpPost, RequirePermission(Permissions.CampaignUpdate)]
    public async Task<IActionResult> Edit(Guid id, int revision, CampaignEditForm form)
    {
        if (!ModelState.IsValid) return After(Result.Invalid("Complete every field: a title, a brief, a positive budget and a deadline."), () => RedirectToAction(nameof(Details), new { id }));
        return After(await campaigns.UpdateAsync(Actor, id, revision, new UpdateCampaignRequest(form.Title, form.Brief, form.Budget, form.Deadline)),
            () => RedirectToAction(nameof(Details), new { id }));
    }

    [HttpPost, RequirePermission(Permissions.CampaignUpdate)]
    public async Task<IActionResult> Publish(Guid id, int revision) =>
        After(await campaigns.PublishAsync(Actor, id, revision), () => RedirectToAction(nameof(Details), new { id }));

    [HttpPost, RequirePermission(Permissions.CampaignUpdate)]
    public async Task<IActionResult> Close(Guid id) =>
        After(await campaigns.CloseAsync(Actor, id), () => RedirectToAction(nameof(Details), new { id }));

    [HttpPost, RequirePermission(Permissions.ApplicationSend)]
    public async Task<IActionResult> Apply(Guid id, OfferTermsForm form) =>
        After(await deals.ApplyAsync(Actor, id, ModelState.IsValid ? form.ToTerms() : null),
            proposal => RedirectToAction("Details", "Partnerships", new { id = proposal }),
            () => RedirectToAction(nameof(Details), new { id }));
}
