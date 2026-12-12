namespace ResolveDesk.Application.Categories;

/// <summary>
/// Read-only category lookups shared by the ticket form and the API.
/// </summary>
public interface ICategoryQueries
{
    Task<IReadOnlyList<CategorySummary>> ListActiveAsync(CancellationToken cancellationToken);

    Task<CategorySummary?> GetActiveByIdAsync(Guid categoryId, CancellationToken cancellationToken);
}

public sealed record CategorySummary(Guid Id, string Name);
