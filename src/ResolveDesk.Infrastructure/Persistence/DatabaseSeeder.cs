using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.Infrastructure.Persistence;

/// <summary>
/// Brings the database up to date and seeds data that must exist for the app to work.
/// Every step checks before it writes, so running it twice changes nothing.
/// </summary>
public sealed class DatabaseSeeder(
    IDbContextFactory<ResolveDeskDbContext> contextFactory,
    RoleManager<IdentityRole<Guid>> roleManager,
    UserManager<ApplicationUser> userManager,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<DatabaseSeeder> logger)
{
    private static readonly string[] RoleNamesToSeed = [RoleNames.Customer, RoleNames.Agent, RoleNames.Admin];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            await context.Database.MigrateAsync(cancellationToken);
        }

        await SeedRolesAsync();
        await SeedAdminAsync();
    }

    private async Task SeedRolesAsync()
    {
        foreach (var roleName in RoleNamesToSeed)
        {
            if (await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(new IdentityRole<Guid>(roleName) { Id = Guid.CreateVersion7() });
            if (!result.Succeeded)
            {
                throw new InvalidOperationException($"Could not create role '{roleName}': {Describe(result)}");
            }
        }
    }

    private async Task SeedAdminAsync()
    {
        var email = configuration["Admin:Email"];
        var password = configuration["Admin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "Admin user not seeded: set Admin:Email and Admin:Password (ADMIN_EMAIL and ADMIN_PASSWORD in .env).");
            return;
        }

        var admin = await userManager.FindByEmailAsync(email);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                Id = Guid.CreateVersion7(),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = configuration["Admin:DisplayName"] ?? "Administrator",
                IsActive = true,
                LockoutEnabled = true,
                CreatedAt = timeProvider.GetUtcNow()
            };

            var createResult = await userManager.CreateAsync(admin, password);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException($"Could not create the admin user: {Describe(createResult)}");
            }

            logger.LogInformation("Created the admin user {Email}.", email);
        }

        if (!await userManager.IsInRoleAsync(admin, RoleNames.Admin))
        {
            var roleResult = await userManager.AddToRoleAsync(admin, RoleNames.Admin);
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException($"Could not add {email} to the Admin role: {Describe(roleResult)}");
            }
        }
    }

    private static string Describe(IdentityResult result) =>
        string.Join(", ", result.Errors.Select(error => $"{error.Code}: {error.Description}"));
}
