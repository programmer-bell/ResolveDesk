namespace ResolveDesk.Application.Categories;

/// <summary>
/// Admin-only category operations. Categories are never deleted because tickets point at them.
/// </summary>
public interface ICategoryManagement
{
    Task<IReadOnlyList<CategoryAdminSummary>> ListAllAsync(CancellationToken cancellationToken);

    Task<CategoryResult> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken);

    Task<CategoryResult> UpdateAsync(
        Guid categoryId,
        UpdateCategoryRequest request,
        CancellationToken cancellationToken);

    Task<CategoryResult> RenameAsync(Guid categoryId, string? name, CancellationToken cancellationToken);

    Task<CategoryResult> ToggleActiveAsync(Guid categoryId, CancellationToken cancellationToken);
}

public sealed record CategoryAdminSummary(Guid Id, string Name, bool IsActive, DateTimeOffset CreatedAt);

public sealed record CreateCategoryRequest(string? Name);

public sealed record UpdateCategoryRequest(string? Name, bool IsActive);

public enum CategoryResultStatus
{
    Success,
    ValidationFailed,
    NotFound
}

public sealed record CategoryResult(
    CategoryResultStatus Status,
    Guid? CategoryId,
    IReadOnlyList<string> Errors)
{
    public bool Succeeded => Status == CategoryResultStatus.Success;

    public static CategoryResult Success(Guid categoryId) =>
        new(CategoryResultStatus.Success, categoryId, []);

    public static CategoryResult ValidationFailure(IReadOnlyList<string> errors) =>
        new(CategoryResultStatus.ValidationFailed, null, errors);

    public static CategoryResult NotFound() =>
        new(CategoryResultStatus.NotFound, null, ["The category was not found."]);
}
