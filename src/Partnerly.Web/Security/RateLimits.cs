using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Partnerly.Web.Security;

public sealed class RateLimitOptions
{
    /// <summary>Auth form posts (login, register, forgot, resend, reset) per client IP per window.</summary>
    public int AuthPerIp { get; set; } = 20;
    /// <summary>Auth form posts per email address per window, whichever IP they come from.</summary>
    public int AuthPerEmail { get; set; } = 8;
    /// <summary>Invitation sends/acceptances per signed-in user (or IP) per window.</summary>
    public int InvitationsPerUser { get; set; } = 20;
    /// <summary>/api/v1 requests per user (or IP) per window.</summary>
    public int ApiPerUser { get; set; } = 120;
    /// <summary>File uploads (shared files and submissions with files) per signed-in user per window.</summary>
    public int UploadsPerUser { get; set; } = 20;
    /// <summary>Report exports (CSV) per signed-in user per window.</summary>
    public int ExportsPerUser { get; set; } = 5;
    /// <summary>Moderation reports per signed-in user per window (the service also caps reports per day).</summary>
    public int ReportsPerUser { get; set; } = 5;
    public int WindowSeconds { get; set; } = 60;
    public int EmailWindowSeconds { get; set; } = 900;
}

/// <summary>Built-in ASP.NET Core rate limiter policies plus a per-email limiter used inside the account actions.</summary>
public static class RateLimits
{
    public const string Auth = "auth";
    public const string Invitations = "invitations";
    public const string Api = "api";
    public const string Uploads = "uploads";
    public const string Exports = "exports";
    public const string Reports = "reports";

    public static IServiceCollection AddPartnerlyRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection("RateLimiting").Get<RateLimitOptions>() ?? new RateLimitOptions();
        services.AddSingleton(options);
        services.AddSingleton<EmailRateLimiter>();
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(Auth, context => Fixed(Ip(context), options.AuthPerIp, options.WindowSeconds));
            limiter.AddPolicy(Invitations, context => Fixed(UserOrIp(context), options.InvitationsPerUser, options.WindowSeconds));
            limiter.AddPolicy(Api, context => Fixed(UserOrIp(context), options.ApiPerUser, options.WindowSeconds));
            limiter.AddPolicy(Uploads, context => Fixed(UserOrIp(context), options.UploadsPerUser, options.WindowSeconds));
            limiter.AddPolicy(Exports, context => Fixed(UserOrIp(context), options.ExportsPerUser, options.WindowSeconds));
            limiter.AddPolicy(Reports, context => Fixed(UserOrIp(context), options.ReportsPerUser, options.WindowSeconds));
        });
        return services;
    }

    private static RateLimitPartition<string> Fixed(string key, int limit, int seconds) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit, Window = TimeSpan.FromSeconds(seconds), QueueLimit = 0, AutoReplenishment = true
        });

    // RemoteIpAddress is the client address after ForwardedHeaders processing (trusted proxies only).
    private static string Ip(HttpContext context) => "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");

    private static string UserOrIp(HttpContext context) =>
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } user ? "user:" + user : Ip(context);
}

/// <summary>Fixed-window limiter keyed by normalized email, so one address cannot be hammered from many IPs.</summary>
public sealed class EmailRateLimiter(RateLimitOptions options) : IDisposable
{
    private readonly PartitionedRateLimiter<string> limiter = PartitionedRateLimiter.Create<string, string>(email =>
        RateLimitPartition.GetFixedWindowLimiter(email, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = options.AuthPerEmail, Window = TimeSpan.FromSeconds(options.EmailWindowSeconds), QueueLimit = 0, AutoReplenishment = true
        }));

    /// <summary>Returns false when this email has used up its attempts for the window.</summary>
    public bool TryAcquire(string purpose, string? email)
    {
        var key = $"{purpose}:{(email ?? "").Trim().ToUpperInvariant()}";
        using var lease = limiter.AttemptAcquire(key);
        return lease.IsAcquired;
    }

    public void Dispose() => limiter.Dispose();
}
