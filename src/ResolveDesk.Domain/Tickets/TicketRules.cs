namespace ResolveDesk.Domain.Tickets;

/// <summary>
/// Rules for the text a customer enters when creating a ticket (docs/FEATURES.md section 3).
/// </summary>
public static class TicketRules
{
    public const int TitleMinLength = 5;
    public const int TitleMaxLength = 150;
    public const int DescriptionMinLength = 10;
    public const int DescriptionMaxLength = 5000;

    public static IReadOnlyList<string> Validate(string? title, string? description)
    {
        var errors = new List<string>(2);
        var trimmedTitle = title?.Trim() ?? string.Empty;
        var trimmedDescription = description?.Trim() ?? string.Empty;

        if (trimmedTitle.Length is < TitleMinLength or > TitleMaxLength)
        {
            errors.Add($"The title must be {TitleMinLength} to {TitleMaxLength} characters long.");
        }

        if (trimmedDescription.Length is < DescriptionMinLength or > DescriptionMaxLength)
        {
            errors.Add(
                $"The description must be {DescriptionMinLength} to {DescriptionMaxLength} characters long.");
        }

        return errors;
    }
}
