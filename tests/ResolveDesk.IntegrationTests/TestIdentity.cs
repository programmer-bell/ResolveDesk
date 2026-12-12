using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.IntegrationTests;

/// <summary>
/// Shared helpers for tests that need real Identity users in the Compose test database.
/// </summary>
internal static class TestIdentity
{
    public const string Password = "Password123!";

    public static string UniqueEmail() => $"user-{Guid.NewGuid():N}@example.com";

    public static async Task EnsureRolesAsync(WebApplicationFactory<Program> factory)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        foreach (var roleName in new[] { RoleNames.Customer, RoleNames.Agent, RoleNames.Admin })
        {
            if (await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(new IdentityRole<Guid>(roleName) { Id = Guid.CreateVersion7() });
            if (!result.Succeeded && !await roleManager.RoleExistsAsync(roleName))
            {
                throw new InvalidOperationException(
                    $"Could not create role {roleName}: {string.Join(", ", result.Errors.Select(error => error.Description))}");
            }
        }
    }

    public static async Task CreateUserAsync(
        WebApplicationFactory<Program> factory, string email, bool isActive = true, params string[] roles)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        if (roles.Length > 0)
        {
            await EnsureRolesAsync(factory);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = "Test User",
            IsActive = isActive,
            LockoutEnabled = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var result = await userManager.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(error => error.Description)));

        foreach (var role in roles)
        {
            var roleResult = await userManager.AddToRoleAsync(user, role);
            Assert.True(roleResult.Succeeded, string.Join(", ", roleResult.Errors.Select(error => error.Description)));
        }
    }

    public static async Task<Guid> CreateUserAndGetIdAsync(
        WebApplicationFactory<Program> factory, string email, bool isActive = true, params string[] roles)
    {
        await CreateUserAsync(factory, email, isActive, roles);

        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        return user.Id;
    }

    public static async Task DeleteUserAsync(WebApplicationFactory<Program> factory, string email)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        if (user is not null)
        {
            var result = await userManager.DeleteAsync(user);
            Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(error => error.Description)));
        }
    }
}
