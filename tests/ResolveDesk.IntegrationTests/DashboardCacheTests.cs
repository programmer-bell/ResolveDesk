using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ResolveDesk.Application.Dashboard;
using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Dashboard;
using ResolveDesk.Infrastructure.Persistence;
using StackExchange.Redis;

namespace ResolveDesk.IntegrationTests;

public class DashboardCacheTests
{
    private const string RedisKey = "resolvedesk:dashboard:summary";

    [Fact]
    public async Task Summary_is_cached_in_Redis_for_thirty_seconds()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            await TestDashboard.ClearCacheAsync(factory);
            await using var scope = factory.Services.CreateAsyncScope();
            var cached = scope.ServiceProvider.GetRequiredService<IDashboardQueries>();
            var inner = scope.ServiceProvider.GetRequiredService<DashboardQueries>();
            var cache = scope.ServiceProvider.GetRequiredService<HybridCache>();

            var first = await cached.GetSummaryAsync(CancellationToken.None);
            Assert.Equal((await inner.GetSummaryAsync(CancellationToken.None)).Open, first.Open);

            await InsertTicketAsync(factory, customerId, categoryId);

            var second = await cached.GetSummaryAsync(CancellationToken.None);
            Assert.Equal(first.Open, second.Open); // still the cached snapshot
            var direct = await inner.GetSummaryAsync(CancellationToken.None);
            Assert.Equal(first.Open + 1, direct.Open); // PostgreSQL already has the new ticket

            var redis = scope.ServiceProvider.GetRequiredService<IConnectionMultiplexer>();
            var database = redis.GetDatabase();
            Assert.True(await database.KeyExistsAsync(RedisKey));
            var ttl = await database.KeyTimeToLiveAsync(RedisKey);
            Assert.NotNull(ttl);
            Assert.InRange(ttl.Value, TimeSpan.Zero, CachedDashboardQueries.CacheDuration);

            // Invalidating through HybridCache clears both local and Redis copies.
            await cache.RemoveAsync(CachedDashboardQueries.CacheKey);
            var refreshed = await cached.GetSummaryAsync(CancellationToken.None);
            Assert.Equal(direct.Open, refreshed.Open);
        }
        finally
        {
            await TestDashboard.ClearCacheAsync(factory);
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Dashboard_still_works_when_the_distributed_cache_fails()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDistributedCache>();
                services.AddSingleton<IDistributedCache, BrokenDistributedCache>();
            });
        });
        var customerEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            await InsertTicketAsync(factory, customerId, categoryId);

            await using var scope = factory.Services.CreateAsyncScope();
            var cached = scope.ServiceProvider.GetRequiredService<IDashboardQueries>();
            var inner = scope.ServiceProvider.GetRequiredService<DashboardQueries>();

            var summary = await cached.GetSummaryAsync(CancellationToken.None);

            Assert.Equal((await inner.GetSummaryAsync(CancellationToken.None)).Open, summary.Open);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
        }
    }

    private static async Task InsertTicketAsync(
        WebApplicationFactory<Program> factory,
        Guid customerId,
        Guid categoryId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        var policy = await context.SlaPolicies.SingleAsync(candidate => candidate.Priority == Priority.Normal);
        var ticket = Ticket.Create(
            "Printer is broken",
            "The office printer refuses to print anything.",
            categoryId,
            customerId,
            DateTimeOffset.UtcNow,
            policy);
        context.Tickets.Add(ticket);
        await context.SaveChangesAsync();
    }

    private sealed class BrokenDistributedCache : IDistributedCache
    {
        public byte[]? Get(string key) => throw new InvalidOperationException("Redis is down.");

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) =>
            throw new InvalidOperationException("Redis is down.");

        public void Refresh(string key) => throw new InvalidOperationException("Redis is down.");

        public Task RefreshAsync(string key, CancellationToken token = default) =>
            throw new InvalidOperationException("Redis is down.");

        public void Remove(string key) => throw new InvalidOperationException("Redis is down.");

        public Task RemoveAsync(string key, CancellationToken token = default) =>
            throw new InvalidOperationException("Redis is down.");

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) =>
            throw new InvalidOperationException("Redis is down.");

        public Task SetAsync(
            string key,
            byte[] value,
            DistributedCacheEntryOptions options,
            CancellationToken token = default) =>
            throw new InvalidOperationException("Redis is down.");
    }
}
