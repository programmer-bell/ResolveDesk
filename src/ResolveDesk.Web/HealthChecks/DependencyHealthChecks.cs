using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ResolveDesk.Infrastructure.Persistence;
using StackExchange.Redis;

namespace ResolveDesk.Web.HealthChecks;

/// <summary>Readiness check for PostgreSQL, the application's source of truth.</summary>
public sealed class DatabaseHealthCheck(IDbContextFactory<ResolveDeskDbContext> contextFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
            return await database.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("PostgreSQL is unreachable.");
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL is unreachable.", exception);
        }
    }
}

/// <summary>
/// Readiness check for Redis. Redis holds Data Protection keys as well as the
/// dashboard's secondary cache, so the app should not report ready without it.
/// </summary>
public sealed class RedisHealthCheck(IConnectionMultiplexer redis) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var ping = await redis.GetDatabase().PingAsync();
            return ping == TimeSpan.Zero && !redis.IsConnected
                ? HealthCheckResult.Unhealthy("Redis is unreachable.")
                : HealthCheckResult.Healthy();
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy("Redis is unreachable.", exception);
        }
    }
}
