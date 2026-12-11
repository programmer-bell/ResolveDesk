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
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = request.Email,
            Email = request.Email,
            DisplayName = request.DisplayName,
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
