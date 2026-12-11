using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

/// <summary>
/// The Compose test database may be empty on a clean checkout. Migrate once per test run
/// before any helper reads or writes a table.
/// </summary>
internal static class TestDatabase
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool migrated;

    public static async Task EnsureMigratedAsync(WebApplicationFactory<Program> factory)
    {
        if (migrated)
        {
            return;
        }

        await Gate.WaitAsync();
        try
        {
            if (migrated)
            {
                return;
            }

            await using var scope = factory.Services.CreateAsyncScope();
            var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
            await using var context = await contextFactory.CreateDbContextAsync();
            await context.Database.MigrateAsync();
            migrated = true;
        }
        finally
        {
            Gate.Release();
        }
    }
}
