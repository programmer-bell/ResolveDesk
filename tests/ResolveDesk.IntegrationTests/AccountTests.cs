using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Identity;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

public class AccountTests
{
    [Fact]
    public async Task Register_creates_a_customer_and_signs_in()
    {
        using var factory = new WebApplicationFactory<Program>();
        await TestIdentity.EnsureRolesAsync(factory);
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();

        try
        {
            var response = await TestBrowser.PostFormAsync(client, "/register", RegisterFields(email));

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains(email, await client.GetStringAsync("/"));

            await using var scope = factory.Services.CreateAsyncScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByEmailAsync(email);
            Assert.NotNull(user);
            Assert.True(await userManager.IsInRoleAsync(user, RoleNames.Customer));
            Assert.False(await userManager.IsInRoleAsync(user, RoleNames.Admin));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Register_rejects_an_email_that_is_already_taken()
    {
        using var factory = new WebApplicationFactory<Program>();
        await TestIdentity.EnsureRolesAsync(factory);
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();

        try
        {
            var first = await TestBrowser.PostFormAsync(client, "/register", RegisterFields(email));
            Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);

            var second = await TestBrowser.PostFormAsync(client, "/register", RegisterFields(email));

            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Contains("already taken", await second.Content.ReadAsStringAsync());

            await using var scope = factory.Services.CreateAsyncScope();
            var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
            await using var context = await contextFactory.CreateDbContextAsync();
            Assert.Equal(1, await context.Users.CountAsync(user => user.Email == email));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Login_with_valid_credentials_signs_in()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email);

        try
        {
            var response = await TestBrowser.PostFormAsync(client, "/login", LoginFields(email, TestIdentity.Password));

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains(email, await client.GetStringAsync("/"));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Login_with_wrong_password_is_rejected()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email);

        try
        {
            var response = await TestBrowser.PostFormAsync(client, "/login", LoginFields(email, "WrongPassword123!"));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Invalid login attempt", await response.Content.ReadAsStringAsync());
            Assert.DoesNotContain(email, await client.GetStringAsync("/"));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Login_is_rejected_for_an_inactive_user()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email, isActive: false);

        try
        {
            var response = await TestBrowser.PostFormAsync(client, "/login", LoginFields(email, TestIdentity.Password));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("disabled", await response.Content.ReadAsStringAsync());
            Assert.DoesNotContain(email, await client.GetStringAsync("/"));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Logout_clears_the_session()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email);

        try
        {
            await TestBrowser.PostFormAsync(client, "/login", LoginFields(email, TestIdentity.Password));
            Assert.Contains(email, await client.GetStringAsync("/"));

            var home = await client.GetStringAsync("/");
            var antiforgeryToken = TestBrowser.ExtractAntiforgeryToken(home);
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = antiforgeryToken
            });

            var response = await client.PostAsync("/logout", content);

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.DoesNotContain(email, await client.GetStringAsync("/"));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    private static Dictionary<string, string> RegisterFields(string email) => new()
    {
        ["_handler"] = "register",
        ["Input.DisplayName"] = "Test User",
        ["Input.Email"] = email,
        ["Input.Password"] = TestIdentity.Password,
        ["Input.ConfirmPassword"] = TestIdentity.Password
    };

    private static Dictionary<string, string> LoginFields(string email, string password) => new()
    {
        ["_handler"] = "login",
        ["Input.Email"] = email,
        ["Input.Password"] = password
    };
}
