using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Domain.Categories;
using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

public class DatabaseTests
{
    [Fact]
    public async Task Context_can_connect_to_postgres()
    {
        using var factory = new WebApplicationFactory<Program>();
        await using var context = await CreateMigratedContextAsync(factory);

        Assert.True(await context.Database.CanConnectAsync());
    }

    [Fact]
    public async Task Migrations_seed_sla_policies_and_categories()
    {
        using var factory = new WebApplicationFactory<Program>();
        await using var context = await CreateMigratedContextAsync(factory);

        var policies = await context.SlaPolicies.ToDictionaryAsync(policy => policy.Priority);

        Assert.Equal(4, policies.Count);
        Assert.Equal(60, policies[Priority.Urgent].FirstResponseMinutes);
        Assert.Equal(480, policies[Priority.Urgent].ResolutionMinutes);
        Assert.Equal(240, policies[Priority.High].FirstResponseMinutes);
        Assert.Equal(1440, policies[Priority.High].ResolutionMinutes);
        Assert.Equal(480, policies[Priority.Normal].FirstResponseMinutes);
        Assert.Equal(4320, policies[Priority.Normal].ResolutionMinutes);
        Assert.Equal(1440, policies[Priority.Low].FirstResponseMinutes);
        Assert.Equal(7200, policies[Priority.Low].ResolutionMinutes);

        var categoryNames = await context.Categories.Select(category => category.Name).ToListAsync();
        foreach (var expected in new[] { "Hardware", "Software", "Network", "Account", "Other" })
        {
            Assert.Contains(expected, categoryNames);
        }
    }

    [Fact]
    public async Task Duplicate_category_name_is_rejected()
    {
        using var factory = new WebApplicationFactory<Program>();
        await using var context = await CreateMigratedContextAsync(factory);

        context.Categories.Add(new Category
        {
            Id = Guid.CreateVersion7(),
            Name = "Hardware",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Sla_policy_minutes_must_be_positive()
    {
        using var factory = new WebApplicationFactory<Program>();
        await using var context = await CreateMigratedContextAsync(factory);

        context.SlaPolicies.Add(new SlaPolicy
        {
            Priority = (Priority)99,
            FirstResponseMinutes = 0,
            ResolutionMinutes = 60
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    private static async Task<ResolveDeskDbContext> CreateMigratedContextAsync(WebApplicationFactory<Program> factory)
    {
        var contextFactory = factory.Services.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        var context = await contextFactory.CreateDbContextAsync();
        await context.Database.MigrateAsync();
        return context;
    }
}
