using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>
/// Base for signed-in pages. Controllers bind the form, call one application service method with the server-resolved
/// <see cref="ActorContext"/>, and map the typed result: NotFound → 404, Forbidden → 403, validation/conflict → message.
/// </summary>
public abstract class PartnerlyController : Controller
{
    protected ActorContext Actor =>
        HttpContext.RequestServices.GetRequiredService<CurrentActor>().Actor
        ?? throw new InvalidOperationException("Actor is resolved for authenticated requests only.");

    protected IActionResult Show<T>(Result<T> result, Func<T, IActionResult> onSuccess) => result.Status switch
    {
        ResultStatus.Ok => onSuccess(result.Value!),
        ResultStatus.NotFound => NotFound(),
        ResultStatus.Forbidden => Forbid(),
        _ => BadRequest()
    };

    /// <summary>For POST-redirect-GET: the message goes to the next page; hidden records still answer 404.</summary>
    protected IActionResult After(Result result, Func<IActionResult> next) => After(result.Status, result.Message, next);

    protected IActionResult After<T>(Result<T> result, Func<T, IActionResult> onSuccess, Func<IActionResult> onFailure) =>
        result.Succeeded ? Flash(result.Message, () => onSuccess(result.Value!)) : After(result.Status, result.Message, onFailure);

    private IActionResult After(ResultStatus status, string? message, Func<IActionResult> next) => status switch
    {
        ResultStatus.NotFound => NotFound(),
        ResultStatus.Forbidden => Forbid(),
        _ => Flash(message, next)
    };

    private IActionResult Flash(string? message, Func<IActionResult> next)
    {
        if (!string.IsNullOrEmpty(message)) TempData["Status"] = message;
        return next();
    }
}
