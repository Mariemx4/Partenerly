using Partnerly.Application;

namespace Partnerly.Web.Security;

/// <summary>
/// V4b E1: a signed-in person who has not accepted the CURRENT terms and privacy versions is sent to /Legal/Accept before
/// anything else (pages: redirect back afterwards; API and other requests: 403). Signing out, the legal pages, account and
/// security pages, static files and health checks stay reachable. Re-checked on every request, so raising a version applies
/// immediately to every session.
/// </summary>
public sealed class TermsGateMiddleware(RequestDelegate next)
{
    private static readonly string[] Open = ["/Legal", "/Account", "/Security/Confirm", "/MyData", "/health", "/Home/Status", "/Home/Error", "/css", "/js", "/images", "/favicon"];

    public async Task InvokeAsync(HttpContext context, CurrentActor current, AccountService accounts)
    {
        var path = context.Request.Path;
        if (current.Actor is { } actor && !Open.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase))
            && !await accounts.AcceptedCurrentAsync(actor.UserId))
        {
            if (HttpMethods.IsGet(context.Request.Method) && !path.StartsWithSegments("/api"))
            {
                var back = path + context.Request.QueryString;
                context.Response.Redirect("/Legal/Accept?returnUrl=" + Uri.EscapeDataString(back));
            }
            else context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next(context);
    }
}
