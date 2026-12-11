using Microsoft.AspNetCore.Identity;

namespace ResolveDesk.Infrastructure.Identity;

/// <summary>
/// Identity user with the extra profile columns from docs/DATABASE.md.
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
}
