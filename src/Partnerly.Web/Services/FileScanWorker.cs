using Partnerly.Application;
using Partnerly.Infrastructure;

namespace Partnerly.Web.Services;

/// <summary>Scanner settings ("Files:Scanner"): Mode "clamav" (Host, Port, TimeoutSeconds) or "development-allow" (Development only).</summary>
public static class MalwareScanning
{
    public const string ClamAv = "clamav", DevelopmentAllow = "development-allow";

    public static IServiceCollection AddPartnerlyMalwareScanning(this IServiceCollection services, IConfiguration configuration)
    {
        var mode = configuration["Files:Scanner:Mode"] ?? ClamAv;
        if (mode == DevelopmentAllow) services.AddSingleton<IMalwareScanner, DevelopmentAllowScanner>();
        else
            services.AddSingleton<IMalwareScanner>(new ClamAvScanner(configuration["Files:Scanner:Host"] ?? "127.0.0.1",
                configuration.GetValue<int?>("Files:Scanner:Port") ?? 3310, TimeSpan.FromSeconds(configuration.GetValue<int?>("Files:Scanner:TimeoutSeconds") ?? 30)));
        services.AddHostedService<FileScanWorker>();
        return services;
    }
}

/// <summary>Scans pending uploads every Files:Scanner:IntervalSeconds (default 10). Errors are logged; the next pass retries.</summary>
public sealed class FileScanWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<FileScanWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue<int?>("Files:Scanner:IntervalSeconds") ?? 10));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<FileScanService>().ScanPendingAsync(cancellationToken: stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The malware scan pass failed; it will run again.");
            }
            try { await Task.Delay(interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
