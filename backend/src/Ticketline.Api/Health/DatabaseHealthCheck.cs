using Microsoft.Extensions.Diagnostics.HealthChecks;
using Ticketline.Api.Data;

namespace Ticketline.Api.Health;

/// <summary>Reports whether the API can open a connection to PostgreSQL.</summary>
public sealed class DatabaseHealthCheck(TicketlineDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy("Database is reachable.")
                : HealthCheckResult.Unhealthy("Database is not reachable.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Database check failed.", ex);
        }
    }
}
