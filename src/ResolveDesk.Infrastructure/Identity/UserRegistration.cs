using Microsoft.AspNetCore.Identity;
using ResolveDesk.Application.Users;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.Infrastructure.Identity;

public sealed class UserRegistration(UserManager<ApplicationUser> userManager, TimeProvider timeProvider)
    : IUserRegistration
{
    public async Task<RegistrationResult> RegisterCustomerAsync(
        RegistrationRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim() ?? string.Empty;
        var displayName = request.DisplayName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email))
        {
            return RegistrationResult.Failure(["An email address is required."]);
        }

        if (displayName.Length is < 1 or > 100)
        {
            return RegistrationResult.Failure(["The display name must be 1 to 100 characters long."]);
        }

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            DisplayName = displayName,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = timeProvider.GetUtcNow()
        };

        var createResult = await userManager.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            return RegistrationResult.Failure(createResult.Errors.Select(error => error.Description).ToArray());
        }

        // Self-registration always creates a Customer; only an Admin creates Agents (docs/FEATURES.md).
        var roleResult = await userManager.AddToRoleAsync(user, RoleNames.Customer);
        if (!roleResult.Succeeded)
        {
            await userManager.DeleteAsync(user);
            return RegistrationResult.Failure(roleResult.Errors.Select(error => error.Description).ToArray());
        }

        return RegistrationResult.Success(user.Id);
    }
}
