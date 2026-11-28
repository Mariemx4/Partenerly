using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Partnerly.Application;

namespace Partnerly.Web.Security;

/// <summary>
/// The one way an authorized file leaves the app: the verified Content-Type (never the client's), attachment unless it
/// is an image, no sniffing, no scripts, no framing, no caching.
/// </summary>
public static class FileResponses
{
    public static IActionResult Send(Controller controller, FileDownload file)
    {
        var response = controller.Response;
        var disposition = new ContentDispositionHeaderValue(file.Inline ? "inline" : "attachment");
        disposition.SetHttpFileName(file.FileName);
        response.Headers.ContentDisposition = disposition.ToString();
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        response.Headers.CacheControl = "private, no-store";
        return new FileStreamResult(file.Content, file.ContentType) { EnableRangeProcessing = true };
    }
}
