using Partnerly.Application;

namespace Partnerly.Web.Security;

/// <summary>Upload configuration ("Files" section) and the request-size cap of the upload actions.</summary>
public static class UploadLimits
{
    /// <summary>Largest multipart request an upload action accepts (Kestrel/form limit). Per-file caps are checked again in the service.</summary>
    public const long MaxRequestBytes = 120L * 1024 * 1024;

    /// <summary>Files:Root, or App_Data/files under the content root in Development (never inside wwwroot).</summary>
    public static string Root(IConfiguration configuration, IHostEnvironment environment) =>
        configuration["Files:Root"] is { Length: > 0 } root ? root : Path.Combine(environment.ContentRootPath, "App_Data", "files");

    public static FileLimits From(IConfiguration configuration)
    {
        var defaults = new FileLimits();
        return new FileLimits(
            configuration.GetValue("Files:MaxVideoBytes", defaults.MaxVideoBytes),
            configuration.GetValue("Files:MaxOtherBytes", defaults.MaxOtherBytes),
            configuration.GetValue("Files:MaxFilesPerUpload", defaults.MaxFilesPerUpload));
    }

    public static IReadOnlyList<UploadInput> Inputs(IEnumerable<IFormFile>? files) =>
        (files ?? []).Where(f => f != null).Select(f => new UploadInput(f.FileName, f.Length, f.OpenReadStream)).ToList();
}
