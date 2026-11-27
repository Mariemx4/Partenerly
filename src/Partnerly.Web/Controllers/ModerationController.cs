using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

[RequirePlatformModerator]
public sealed class ModerationController(ModerationService moderation) : PartnerlyController
{
    public async Task<IActionResult> Index() => Show(await moderation.ListAsync(Actor), View);

    [HttpPost]
    public async Task<IActionResult> Visibility(Guid id, bool hidden) =>
        After(await moderation.SetVisibilityAsync(Actor, id, hidden), () => RedirectToAction(nameof(Index)));
}
