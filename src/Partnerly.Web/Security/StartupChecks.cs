namespace Partnerly.Web.Security;

/// <summary>Demo sign-in buttons arrive in V1; until then only tests read this flag.</summary>
public sealed class DemoOptions
{
    public bool Enabled { get; set; }
}

/// <summary>
/// Fails fast outside Development when required secrets are missing or development-only features are switched on.
/// Messages name the setting, never its value.
/// </summary>
public static class StartupChecks
{
    public const string DevelopmentDatabasePassword = "local-partnerly";
    /// <summary>clamd's default StreamMaxLength (ClamAV 1.4): 100 MB. Raise both together if videos must be larger.</summary>
    public const long DefaultScannerMaxStreamBytes = 100L * 1024 * 1024;

    public static IReadOnlyList<string> Problems(IConfiguration configuration, IHostEnvironment environment)
    {
        var problems = new List<string>();
        // In every environment: uploads must never be stored where the static file middleware could serve them.
        var files = Path.GetFullPath(UploadLimits.Root(configuration, environment));
        var webRoot = Path.GetFullPath(Path.Combine(environment.ContentRootPath, "wwwroot"));
        if (files.Equals(webRoot, StringComparison.OrdinalIgnoreCase) || files.StartsWith(webRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            problems.Add("Files:Root must be outside wwwroot.");
        var limits = UploadLimits.From(configuration);
        if (limits.MaxOtherBytes <= 0 || limits.MaxVideoBytes <= 0 || Math.Max(limits.MaxOtherBytes, limits.MaxVideoBytes) > UploadLimits.MaxRequestBytes)
            problems.Add($"Files size limits must be between 1 byte and {UploadLimits.MaxRequestBytes} bytes.");
        if (environment.IsDevelopment()) return problems;
        Require("Files:Root");

        void Require(string key)
        {
            if (string.IsNullOrWhiteSpace(configuration[key])) problems.Add($"{key} is required.");
        }

        Require("ConnectionStrings:Partnerly");
        if (configuration.GetConnectionString("Partnerly")?.Contains(DevelopmentDatabasePassword, StringComparison.Ordinal) == true)
            problems.Add("ConnectionStrings:Partnerly uses the development password.");
        Require("Mail:Host");
        // V4b E3: the production relay is authenticated and uses TLS (STARTTLS); credentials come from secrets.
        Require("Mail:Username");
        Require("Mail:Password");
        if (!configuration.GetValue<bool>("Mail:EnableSsl")) problems.Add("Mail:EnableSsl must be true outside Development.");
        Require("Mail:Origin");
        if (configuration["Mail:Origin"] is { Length: > 0 } origin && !origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            problems.Add("Mail:Origin must be an https:// address.");
        Require("DataProtection:KeysPath");
        Require("DataProtection:CertificatePath");
        Require("DataProtection:CertificatePassword");
        if (configuration.GetValue<bool>("Seed:Enabled")) problems.Add("Seed:Enabled must be false outside Development.");
        if (configuration.GetValue<bool>("Demo:Enabled")) problems.Add("Demo:Enabled must be false outside Development.");
        if ((configuration["Files:Scanner:Mode"] ?? "clamav") != "clamav") problems.Add("Files:Scanner:Mode must be clamav outside Development.");
        Require("Files:Scanner:Host");
        // clamd closes INSTREAM connections above StreamMaxLength (100M by default in ClamAV 1.4): a larger upload would
        // never be scanned and would stay "pending" forever. Keep every upload cap within what the scanner accepts.
        var scanLimit = configuration.GetValue("Files:Scanner:MaxStreamBytes", DefaultScannerMaxStreamBytes);
        if (Math.Max(limits.MaxOtherBytes, limits.MaxVideoBytes) > scanLimit)
            problems.Add($"Files size limits must not exceed Files:Scanner:MaxStreamBytes ({scanLimit} bytes, clamd StreamMaxLength).");
        if (configuration.GetValue<bool>("Plans:AllowUnpublished")) problems.Add("Plans:AllowUnpublished must be false outside Development (draft pricing is not approved).");
        if (configuration["AllowedHosts"] is null or "*") problems.Add("AllowedHosts must list the public host name(s).");
        return problems;
    }

    public static void Enforce(IConfiguration configuration, IHostEnvironment environment)
    {
        var problems = Problems(configuration, environment);
        if (problems.Count > 0)
            throw new InvalidOperationException($"Partnerly refuses to start in {environment.EnvironmentName}: " + string.Join(" ", problems));
    }

    /// <summary>
    /// `dotnet Partnerly.Web.dll --healthcheck`: used by the Docker HEALTHCHECK (the runtime image has no curl).
    /// Calls /health on the local port with an allowed Host header; exit code 0 when healthy.
    /// </summary>
    public static async Task<int> ProbeAsync()
    {
        var port = (Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "8080").Split(';', ',')[0];
        var host = (Environment.GetEnvironmentVariable("AllowedHosts") ?? "localhost").Split(';')[0].Trim();
        if (host is "" or "*") host = "localhost";
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/health");
        request.Headers.Host = host;
        try { return (await client.SendAsync(request)).IsSuccessStatusCode ? 0 : 1; }
        catch (HttpRequestException) { return 1; }
        catch (TaskCanceledException) { return 1; }
    }
}
