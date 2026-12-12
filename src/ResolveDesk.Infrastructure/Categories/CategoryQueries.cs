using Microsoft.EntityFrameworkCore;
using ResolveDesk.Application.Categories;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.Infrastructure.Categories;

public sealed class CategoryQueries(IDbContextFactory<ResolveDeskDbContext> contextFactory)
    : ICategoryQueries
{
    public async Task<IReadOnlyList<CategorySummary>> ListActiveAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.Categories
            .AsNoTracking()
            .Where(category => category.IsActive)
            .OrderBy(category => category.Name)
            .Select(category => new CategorySummary(category.Id, category.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<CategorySummary?> GetActiveByIdAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.Categories
            .AsNoTracking()
            .Where(category => category.Id == categoryId && category.IsActive)
            .Select(category => new CategorySummary(category.Id, category.Name))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
