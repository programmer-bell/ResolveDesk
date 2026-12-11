using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

internal static class TestCategories
{
    public static async Task<ResolveDesk.Domain.Categories.Category?> FindAsync(
        WebApplicationFactory<Program> factory,
        Guid categoryId)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        return await context.Categories.AsNoTracking().SingleOrDefaultAsync(category => category.Id == categoryId);
    }

    public static async Task<ResolveDesk.Domain.Categories.Category?> FindByNameAsync(
        WebApplicationFactory<Program> factory,
        string name)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        return await context.Categories.AsNoTracking().SingleOrDefaultAsync(category => category.Name == name);
    }

    public static async Task DeleteAsync(WebApplicationFactory<Program> factory, Guid categoryId)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        var category = await context.Categories.SingleOrDefaultAsync(candidate => candidate.Id == categoryId);
        if (category is not null)
        {
            context.Categories.Remove(category);
            await context.SaveChangesAsync();
        }
    }
}
