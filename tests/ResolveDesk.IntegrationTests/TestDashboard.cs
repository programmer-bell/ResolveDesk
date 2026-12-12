using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Infrastructure.Dashboard;

namespace ResolveDesk.IntegrationTests;

internal static class TestDashboard
{
    /// <summary>Clears both the local and Redis copy before a test reads dashboard counts.</summary>
    public static async Task ClearCacheAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var cache = scope.ServiceProvider.GetRequiredService<HybridCache>();
        await cache.RemoveAsync(CachedDashboardQueries.CacheKey);
    }
}
