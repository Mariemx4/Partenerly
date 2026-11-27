using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed record DiscoverPage(DirectorySearch Search, bool InWorkspace);
public sealed record ProfilePage(DirectoryProfileDetails Details, bool InWorkspace, IReadOnlyList<CampaignChoice> Proposable,
    IReadOnlyList<CampaignSummary> OpenCampaigns, bool CanPropose, string Tab);

/// <summary>
/// The public directory. Explicitly anonymous; the service only returns public profile fields. Signed-in workspaces see it
/// inside their frame, plus what their own permissions allow (their campaigns to propose, the brand's open briefs).
/// </summary>
[AllowAnonymous]
public sealed class DiscoverController(DirectoryService directory, CampaignService campaigns, CurrentActor current) : Controller
{
    public async Task<IActionResult> Index(string? q, WorkspaceType? kind, string? category)
    {
        var actor = current.Actor;
        var inWorkspace = actor is { HasWorkspace: true };
        // A brand discovers creators and a creator discovers brands, unless the reader picks another kind.
        if (kind == null && inWorkspace && !Request.Query.ContainsKey("kind"))
            kind = actor!.WorkspaceType switch { WorkspaceType.Brand => WorkspaceType.Creator, WorkspaceType.Creator => WorkspaceType.Brand, _ => null };
        return View(new DiscoverPage(await directory.SearchAsync(q, kind, category), inWorkspace));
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
        return View(new ProfilePage(profile, actor is { HasWorkspace: true }, proposable, open, canPropose, tab == "reviews" ? "reviews" : "about"));
    }
}
