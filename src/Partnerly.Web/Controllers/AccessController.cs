using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Controllers;

public sealed class AccessController(IPartnerlyData data, UserManager<IdentityUser<Guid>> users) : WorkspacePageController
{
    public async Task<IActionResult> Index()
    {
        ViewBag.Actor = Actor;
        ViewBag.CanInvite = await data.Profiles.AnyAsync(x => x.Id == Actor && x.Kind != WorkspaceKind.Creator);
        return View(await data.Grants.Include(g => g.Owner).Include(g => g.Delegate).AsNoTracking()
            .Where(g => g.OwnerId == Actor || g.DelegateId == Actor).OrderBy(g => g.Owner.Name).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Invite(string email, GrantKind kind)
    {
        if (!await data.Profiles.AnyAsync(x => x.Id == Actor && x.Kind != WorkspaceKind.Creator)) return Forbid();
        if (string.IsNullOrWhiteSpace(email) || !Enum.IsDefined(kind)) return Back("Enter the email of an existing workspace.");
        var user = await users.FindByEmailAsync(email.Trim());
        if (user == null || !user.EmailConfirmed || user.Id == Actor) return Back("Choose another confirmed workspace.");
        if (kind == GrantKind.Agency && !await data.Profiles.AnyAsync(p => p.Id == user.Id && p.Kind == WorkspaceKind.Agency))
            return Back("Choose an agency workspace for an agency mandate.");
        if (await data.Grants.AnyAsync(g => g.OwnerId == Actor && g.DelegateId == user.Id))
            return Back("There is already an invitation or grant for this workspace.");
        data.Grants.Add(new CampaignGrant { Id = Guid.NewGuid(), OwnerId = Actor, DelegateId = user.Id, Kind = kind });
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        { return Back("There is already an invitation for this workspace."); }
        return Back("Invitation added to the recipient’s workspace access page.");
    }

    [HttpPost]
    public async Task<IActionResult> Accept(Guid id)
    {
        var grant = await data.Grants.SingleOrDefaultAsync(g => g.Id == id && g.DelegateId == Actor);
        if (grant == null) return NotFound();
        grant.Accepted = true;
        await data.SaveChangesAsync();
        return Back("Publishing access accepted.");
    }

    [HttpPost]
    public async Task<IActionResult> Remove(Guid id)
    {
        var removed = await data.Grants.Where(g => g.Id == id && (g.OwnerId == Actor || g.DelegateId == Actor)).ExecuteDeleteAsync();
        return removed == 1 ? Back("Publishing access removed.") : NotFound();
    }

    private IActionResult Back(string message)
    {
        TempData["Status"] = message;
        return RedirectToAction(nameof(Index));
    }
}
