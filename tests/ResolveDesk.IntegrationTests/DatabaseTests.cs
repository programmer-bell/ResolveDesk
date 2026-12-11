using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

public class DatabaseTests
{
    [Fact]
    public async Task Context_can_connect_to_postgres()
    {
        using var factory = new WebApplicationFactory<Program>();
        var contextFactory = factory.Services.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();

        await using var context = await contextFactory.CreateDbContextAsync();

        Assert.True(await context.Database.CanConnectAsync());
    }
}
