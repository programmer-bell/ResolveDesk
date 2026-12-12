using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure;
using ResolveDesk.Infrastructure.Identity;
using ResolveDesk.Infrastructure.Persistence;
using StackExchange.Redis;

namespace ResolveDesk.IntegrationTests;

public class IdentityTests
{
    private const string SeedTestEmail = "seed-test-admin@resolvedesk.local";
    private const string SeedTestPassword = "SeedTest123!";

    [Fact]
    public async Task Seeding_creates_roles_and_an_admin_and_is_idempotent()
    {
        using var factory = new WebApplicationFactory<Program>();

        try
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var seeder = CreateSeeder(scope.ServiceProvider);

            await seeder.SeedAsync(CancellationToken.None);
            await seeder.SeedAsync(CancellationToken.None);

            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            foreach (var roleName in new[] { RoleNames.Customer, RoleNames.Agent, RoleNames.Admin })
            {
                Assert.True(await roleManager.RoleExistsAsync(roleName));
            }

            var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
            await using var context = await contextFactory.CreateDbContextAsync();

            Assert.Equal(1, await context.Users.CountAsync(user => user.Email == SeedTestEmail));

            var admin = await context.Users.SingleAsync(user => user.Email == SeedTestEmail);
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True(await userManager.IsInRoleAsync(admin, RoleNames.Admin));
        }
        finally
        {
            // Never leave the known-password seeded admin behind, even on failure.
            await TestIdentity.DeleteUserAsync(factory, SeedTestEmail);
        }
    }

    [Fact]
    public void Data_protection_keys_are_shared_through_redis()
    {
        using var firstFactory = new WebApplicationFactory<Program>();
        var firstProtector = firstFactory.Services
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("test-purpose");
        var protectedValue = firstProtector.Protect("hello");

        var redis = firstFactory.Services.GetRequiredService<IConnectionMultiplexer>();
        Assert.True(redis.GetDatabase().KeyExists(DependencyInjection.DataProtectionKeyName));

        // A second host must read the same key ring from Redis and decrypt the value.
        using var secondFactory = new WebApplicationFactory<Program>();
        var secondProtector = secondFactory.Services
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("test-purpose");

        Assert.Equal("hello", secondProtector.Unprotect(protectedValue));
    }

    private static DatabaseSeeder CreateSeeder(IServiceProvider services)
    {
        var configuration = new ConfigurationManager
        {
            ["Admin:Email"] = SeedTestEmail,
            ["Admin:Password"] = SeedTestPassword,
            ["Admin:DisplayName"] = "Seeded Test Admin"
        };

        return new DatabaseSeeder(
            services.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>(),
            services.GetRequiredService<RoleManager<IdentityRole<Guid>>>(),
            services.GetRequiredService<UserManager<ApplicationUser>>(),
            configuration,
            TimeProvider.System,
            services.GetRequiredService<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>(),
            NullLogger<DatabaseSeeder>.Instance);
    }
}
