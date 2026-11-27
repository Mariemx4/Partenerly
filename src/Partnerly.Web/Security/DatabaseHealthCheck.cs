using Microsoft.Extensions.Diagnostics.HealthChecks;
using Partnerly.Infrastructure;

namespace Partnerly.Web.Security;

/// <summary>Reports only whether the database answers. /health returns "Healthy" or "Unhealthy", nothing else.</summary>
public sealed class DatabaseHealthCheck(PartnerlyDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
}
