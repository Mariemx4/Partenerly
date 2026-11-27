using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers.Api;

/// <summary>
/// The /api/v1 prefix is reserved for the future public API. This single read-only endpoint is a second thin front door
/// over the same <see cref="WorkspaceService"/> method as the web page /Workspace/Select. Cookie auth for now.
/// </summary>
[ApiController, Route("api/v1/workspaces"), EnableRateLimiting(RateLimits.Api)]
public sealed class WorkspacesApiController(WorkspaceService workspaces, CurrentActor current) : ControllerBase
{
    [HttpGet("me"), RequireSignedIn]
    public async Task<ActionResult<MyWorkspacesDto>> Me() => await workspaces.MineAsync(current.Actor!);
}
