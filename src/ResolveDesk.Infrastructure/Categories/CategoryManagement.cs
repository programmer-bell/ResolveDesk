using Microsoft.EntityFrameworkCore;
using Npgsql;
using ResolveDesk.Application.Categories;
using ResolveDesk.Domain.Categories;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.Infrastructure.Categories;

public sealed class CategoryManagement(
    IDbContextFactory<ResolveDeskDbContext> contextFactory,
    TimeProvider timeProvider)
    : ICategoryManagement
{
    public async Task<IReadOnlyList<CategoryAdminSummary>> ListAllAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.Categories
            .AsNoTracking()
            .OrderBy(category => category.Name)
            .Select(category => new CategoryAdminSummary(
                category.Id, category.Name, category.IsActive, category.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<CategoryResult> CreateAsync(
        CreateCategoryRequest request,
        CancellationToken cancellationToken)
    {
        var errors = CategoryRules.ValidateName(request.Name);
        if (errors.Count > 0)
        {
            return CategoryResult.ValidationFailure(errors);
        }

        var name = request.Name!.Trim();
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        if (await NameExistsAsync(context, name, excludedId: null, cancellationToken))
        {
            return CategoryResult.ValidationFailure(["A category with that name already exists."]);
        }

        var category = new Category
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            IsActive = true,
            CreatedAt = timeProvider.GetUtcNow()
        };

        context.Categories.Add(category);
        return await SaveAsync(context, category.Id, cancellationToken);
    }

    public async Task<CategoryResult> UpdateAsync(
        Guid categoryId,
        UpdateCategoryRequest request,
        CancellationToken cancellationToken)
    {
        var errors = CategoryRules.ValidateName(request.Name);
        if (errors.Count > 0)
        {
            return CategoryResult.ValidationFailure(errors);
        }

        var name = request.Name!.Trim();
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var category = await context.Categories.SingleOrDefaultAsync(
            candidate => candidate.Id == categoryId, cancellationToken);
        if (category is null)
        {
            return CategoryResult.NotFound();
        }

        if (await NameExistsAsync(context, name, categoryId, cancellationToken))
        {
            return CategoryResult.ValidationFailure(["A category with that name already exists."]);
        }

        category.Name = name;
        category.IsActive = request.IsActive;
        return await SaveAsync(context, category.Id, cancellationToken);
    }

    public async Task<CategoryResult> RenameAsync(
        Guid categoryId,
        string? name,
        CancellationToken cancellationToken)
    {
        var errors = CategoryRules.ValidateName(name);
        if (errors.Count > 0)
        {
            return CategoryResult.ValidationFailure(errors);
        }

        var trimmedName = name!.Trim();
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var category = await context.Categories.SingleOrDefaultAsync(
            candidate => candidate.Id == categoryId, cancellationToken);
        if (category is null)
        {
            return CategoryResult.NotFound();
        }

        if (await NameExistsAsync(context, trimmedName, categoryId, cancellationToken))
        {
            return CategoryResult.ValidationFailure(["A category with that name already exists."]);
        }

        category.Name = trimmedName;
        return await SaveAsync(context, category.Id, cancellationToken);
    }

    public async Task<CategoryResult> ToggleActiveAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var category = await context.Categories.SingleOrDefaultAsync(
            candidate => candidate.Id == categoryId, cancellationToken);
        if (category is null)
        {
            return CategoryResult.NotFound();
        }

        category.IsActive = !category.IsActive;
        return await SaveAsync(context, category.Id, cancellationToken);
    }

    private static Task<bool> NameExistsAsync(
        ResolveDeskDbContext context,
        string name,
        Guid? excludedId,
        CancellationToken cancellationToken)
    {
        var pattern = EscapeLikePattern(name);
        return context.Categories.AnyAsync(
            category => (excludedId == null || category.Id != excludedId.Value)
                && EF.Functions.ILike(category.Name, pattern, "\\"),
            cancellationToken);
    }

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static async Task<CategoryResult> SaveAsync(
        ResolveDeskDbContext context,
        Guid categoryId,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return CategoryResult.Success(categoryId);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation
            })
        {
            // Two admins can pass the check together; the unique index still wins.
            return CategoryResult.ValidationFailure(["A category with that name already exists."]);
        }
    }
}
