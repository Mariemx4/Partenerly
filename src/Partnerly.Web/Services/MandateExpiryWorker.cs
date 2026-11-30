using Partnerly.Application;

namespace Partnerly.Web.Services;

public sealed class MandateExpiryWorker(IServiceScopeFactory scopes, ILogger<MandateExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<MandateExpiryService>().RunAsync();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Mandate expiry notifications could not be recorded; retrying next cycle."); }
        }
    }
}
