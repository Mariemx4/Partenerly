using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed record DiscoverPage(DirectorySearch Search, bool InWorkspace, bool CanSave = false);
public sealed record ProfilePage(DirectoryProfileDetails Details, bool InWorkspace, IReadOnlyList<CampaignChoice> Proposable,
    IReadOnlyList<CampaignSummary> OpenCampaigns, bool CanPropose, string Tab, bool? Saved = null);

/// <summary>
/// The public directory. Explicitly anonymous; the service only returns public profile fields. Signed-in workspaces see it
/// inside their frame, plus what their own permissions allow (their campaigns to propose, the brand's open briefs).
/// </summary>
[AllowAnonymous]
public sealed class DiscoverController(DirectoryService directory, CampaignService campaigns, CurrentActor current, ProfileService profiles) : Controller
{
    public async Task<IActionResult> Index(string? q, WorkspaceType? kind, string? category, string? fcategory, string? city, string? language,
        long? minFollowers, long? maxFollowers, decimal? minRate, decimal? maxRate)
    {
        // Invalid numbers bind as null; every value is validated again (and unknown ones dropped) in the service.
        var filter = new DirectoryFilter(fcategory, city, language, minFollowers, maxFollowers, minRate, maxRate);
        var actor = current.Actor;
        var inWorkspace = actor is { HasWorkspace: true };
        // A brand discovers creators and a creator discovers brands, unless the reader picks another kind.
        if (kind == null && inWorkspace && !Request.Query.ContainsKey("kind"))
            kind = actor!.WorkspaceType switch { WorkspaceType.Brand => WorkspaceType.Creator, WorkspaceType.Creator => WorkspaceType.Brand, _ => null };
        return View(new DiscoverPage(await directory.SearchAsync(q, kind, category, filter, actor), inWorkspace, actor?.Has(Permissions.DirectorySave) == true));
    }

    public async Task<IActionResult> Details(Guid id, string? tab)
    {
        var result = await directory.GetAsync(id);
        if (!result.Succeeded) return NotFound();
        var actor = current.Actor;
        var profile = result.Value!;
        IReadOnlyList<CampaignChoice> proposable = [];
        IReadOnlyList<CampaignSummary> open = [];
        var canPropose = false;
        if (actor is { HasWorkspace: true })
        {
            if (profile.Profile.Type == WorkspaceType.Creator && profile.Profile.Id != actor.WorkspaceId
                && await campaigns.ProposableAsync(actor) is { Succeeded: true } choices)
            {
                proposable = choices.Value!;
                canPropose = true;
            }
            if (profile.Profile.Type != WorkspaceType.Creator && await campaigns.OpenByOwnerAsync(actor, id) is { Succeeded: true } briefs)
                open = briefs.Value!;
        }
        var saved = actor is { HasWorkspace: true } && actor.Has(Permissions.DirectorySave) && actor.WorkspaceId != id
            ? await directory.IsSavedAsync(actor, id) : (bool?)null;
        return View(new ProfilePage(profile, actor is { HasWorkspace: true }, proposable, open, canPropose,
            tab is "socials" or "portfolio" or "rates" or "reviews" ? tab : "about", saved));
    }

    /// <summary>
    /// Public profile images (avatar, cover, portfolio). Only for public profiles (or your own); the type is the verified
    /// one and the response cannot run scripts or be sniffed.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Image(Guid id, string kind, Guid? item)
    {
        var result = await profiles.ImageAsync(current.Actor, id, kind, item);
        if (!result.Succeeded) return NotFound();
        return FileResponses.Send(this, result.Value!);
    }
}
