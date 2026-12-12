using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using ResolveDesk.Application.Dashboard;

namespace ResolveDesk.Infrastructure.Dashboard;

/// <summary>
/// Caches dashboard snapshots for 30 seconds. PostgreSQL remains the source of truth:
/// if the cache (local or Redis) fails, the query falls back to a direct database read.
/// </summary>
public sealed class CachedDashboardQueries(
    DashboardQueries inner,
    HybridCache cache,
    ILogger<CachedDashboardQueries> logger) : IDashboardQueries
{
    /// <summary>The Redis instance name adds the "resolvedesk:" prefix.</summary>
    public const string CacheKey = "dashboard:summary";

    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    private static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = CacheDuration,
        LocalCacheExpiration = CacheDuration
    };

    public async Task<DashboardSummary> GetSummaryAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetOrCreateAsync(
                CacheKey,
                async token => await inner.GetSummaryAsync(token),
                EntryOptions,
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // A stale dashboard is fine; no dashboard is not. Never cache a fallback result.
            logger.LogWarning(exception, "Dashboard cache is unavailable; reading from the database.");
            return await inner.GetSummaryAsync(cancellationToken);
        }
    }
}
