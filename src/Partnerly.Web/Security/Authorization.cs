using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Partnerly.Application;

namespace Partnerly.Web.Security;

/// <summary>Claim holding the current workspace id inside the auth cookie. Re-validated against memberships on every request.</summary>
public static class WorkspaceClaims
{
    public const string Type = "partnerly:workspace";

    public static Claim For(Guid workspaceId) => new(Type, workspaceId.ToString());

    /// <summary>
    /// The client an agency member selected in the scope selector. Only a request for a scope: the resolver re-reads the
    /// mandate, its active version, dates and the member's assignment on every request and ignores it if any check fails.
    /// </summary>
    public const string ScopeType = "partnerly:scope";

    public static Claim[] For(Guid workspaceId, Guid? clientScope) =>
        clientScope is { } client ? [For(workspaceId), new Claim(ScopeType, client.ToString())] : [For(workspaceId)];
}

/// <summary>The request's <see cref="ActorContext"/>, resolved once by <see cref="ActorContextMiddleware"/>.</summary>
public sealed class CurrentActor
{
    public ActorContext? Actor { get; set; }
}

public sealed class ActorContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ActorResolver resolver, CurrentActor current, Reauthentication reauth,
        IConfiguration configuration, IWebHostEnvironment environment, GovernanceService governance)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            if (await governance.UserSuspendedAsync(userId))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("This account is suspended. Contact Partnerly support.");
                return;
            }
            Guid? workspace = Guid.TryParse(context.User.FindFirstValue(WorkspaceClaims.Type), out var id) ? id : null;
            Guid? scope = Guid.TryParse(context.User.FindFirstValue(WorkspaceClaims.ScopeType), out var client) ? client : null;
            // Staff powers: the sign-in method is re-read from the cookie on every request (amr=mfa, or the Development demo bypass).
            var staff = SignInClaims.Strength(context.User, SignInClaims.DemoAllowed(configuration, environment));
            current.Actor = await resolver.ResolveAsync(userId, workspace, scope, context.Connection.RemoteIpAddress?.ToString(),
                staff, reauth.IsFresh(context, userId));
        }
        await next(context);
    }
}

/// <summary>Requires an active membership in the current workspace whose role grants <paramref name="permission"/>.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(string permission) : AuthorizeAttribute(PartnerlyPolicies.PermissionPrefix + permission)
{
    public string Permission { get; } = permission;
}

/// <summary>
/// Requires <paramref name="permission"/> in the member's OWN role in its home workspace (the agency), whatever client scope
/// is selected: agency pages (clients, creators, team, agency fees) never use delegated client permissions.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequireHomePermissionAttribute(string permission) : AuthorizeAttribute(PartnerlyPolicies.HomePermissionPrefix + permission)
{
    public string Permission { get; } = permission;
}

/// <summary>Requires an active membership in the current workspace, whatever the role (overview, notifications).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireWorkspaceAttribute() : AuthorizeAttribute(PartnerlyPolicies.Workspace);

/// <summary>Requires an active platform admin or moderator grant (PlatformAdmins table).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequirePlatformModeratorAttribute() : AuthorizeAttribute(PartnerlyPolicies.PlatformModerator);

/// <summary>Requires only a signed-in account: choosing a workspace, accepting an invitation, signing out.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireSignedInAttribute() : AuthorizeAttribute;

public static class PartnerlyPolicies
{
    public const string PermissionPrefix = "perm:";
    public const string HomePermissionPrefix = "home:";
    public const string Workspace = "workspace";
    public const string PlatformModerator = "platform:moderator";
}

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;
public sealed record HomePermissionRequirement(string Permission) : IAuthorizationRequirement;
public sealed record WorkspaceRequirement : IAuthorizationRequirement;
public sealed record PlatformModeratorRequirement : IAuthorizationRequirement;

public sealed class PartnerlyPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        IAuthorizationRequirement? requirement = policyName switch
        {
            PartnerlyPolicies.Workspace => new WorkspaceRequirement(),
            PartnerlyPolicies.PlatformModerator => new PlatformModeratorRequirement(),
            _ when policyName.StartsWith(PartnerlyPolicies.PermissionPrefix, StringComparison.Ordinal) =>
                new PermissionRequirement(policyName[PartnerlyPolicies.PermissionPrefix.Length..]),
            _ when policyName.StartsWith(PartnerlyPolicies.HomePermissionPrefix, StringComparison.Ordinal) =>
                new HomePermissionRequirement(policyName[PartnerlyPolicies.HomePermissionPrefix.Length..]),
            _ => null
        };
        return requirement == null
            ? await base.GetPolicyAsync(policyName)
            : new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(requirement).Build();
    }
}

/// <summary>Web-side check. The same rule is applied again inside every application service.</summary>
public sealed class ActorRequirementHandler(CurrentActor current) : IAuthorizationHandler
{
    public Task HandleAsync(AuthorizationHandlerContext context)
    {
        var actor = current.Actor;
        foreach (var requirement in context.PendingRequirements.ToList())
        {
            var met = requirement switch
            {
                PermissionRequirement p => actor?.Has(p.Permission) == true,
                HomePermissionRequirement h => actor?.HasHome(h.Permission) == true,
                WorkspaceRequirement => actor?.HasWorkspace == true,
                PlatformModeratorRequirement => actor?.IsModerator == true,
                _ => (bool?)null
            };
            if (met == true) context.Succeed(requirement);
        }
        return Task.CompletedTask;
    }
}
