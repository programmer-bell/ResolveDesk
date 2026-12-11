namespace ResolveDesk.Domain.Categories;

public static class CategoryRules
{
    public const int NameMaxLength = 60;

    public static IReadOnlyList<string> ValidateName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length is < 1 or > NameMaxLength)
        {
            return [$"The category name must be 1 to {NameMaxLength} characters long."];
        }

        return [];
    }
}
