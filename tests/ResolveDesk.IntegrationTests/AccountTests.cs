using System.Net;
using System.Text.RegularExpressions;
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
    private const string Password = "Password123!";

    [Fact]
    public async Task Register_creates_a_customer_and_signs_in()
    {
        using var factory = new WebApplicationFactory<Program>();
        await EnsureRolesAsync(factory);
        using var client = CreateClient(factory);
        var email = UniqueEmail();

        try
        {
            var response = await PostFormAsync(client, "/register", RegisterFields(email));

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
            await DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Register_rejects_an_email_that_is_already_taken()
    {
        using var factory = new WebApplicationFactory<Program>();
        await EnsureRolesAsync(factory);
        using var client = CreateClient(factory);
        var email = UniqueEmail();

        try
        {
            var first = await PostFormAsync(client, "/register", RegisterFields(email));
            Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);

            var second = await PostFormAsync(client, "/register", RegisterFields(email));

            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Contains("already taken", await second.Content.ReadAsStringAsync());

            await using var scope = factory.Services.CreateAsyncScope();
            var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
            await using var context = await contextFactory.CreateDbContextAsync();
            Assert.Equal(1, await context.Users.CountAsync(user => user.Email == email));
        }
        finally
        {
            await DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Login_with_valid_credentials_signs_in()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        var email = UniqueEmail();
        await CreateUserAsync(factory, email);

        try
        {
            var response = await PostFormAsync(client, "/login", LoginFields(email, Password));

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains(email, await client.GetStringAsync("/"));
        }
        finally
        {
            await DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Login_with_wrong_password_is_rejected()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        var email = UniqueEmail();
        await CreateUserAsync(factory, email);

        try
        {
            var response = await PostFormAsync(client, "/login", LoginFields(email, "WrongPassword123!"));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Invalid login attempt", await response.Content.ReadAsStringAsync());
            Assert.DoesNotContain(email, await client.GetStringAsync("/"));
        }
        finally
        {
            await DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Login_is_rejected_for_an_inactive_user()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        var email = UniqueEmail();
        await CreateUserAsync(factory, email, isActive: false);

        try
        {
            var response = await PostFormAsync(client, "/login", LoginFields(email, Password));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("disabled", await response.Content.ReadAsStringAsync());
            Assert.DoesNotContain(email, await client.GetStringAsync("/"));
        }
        finally
        {
            await DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Logout_clears_the_session()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        var email = UniqueEmail();
        await CreateUserAsync(factory, email);

        try
        {
            await PostFormAsync(client, "/login", LoginFields(email, Password));
            Assert.Contains(email, await client.GetStringAsync("/"));

            var home = await client.GetStringAsync("/");
            var antiforgeryToken = ExtractAntiforgeryToken(home);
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
            await DeleteUserAsync(factory, email);
        }
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static string UniqueEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static Dictionary<string, string> RegisterFields(string email) => new()
    {
        ["_handler"] = "register",
        ["Input.DisplayName"] = "Test User",
        ["Input.Email"] = email,
        ["Input.Password"] = Password,
        ["Input.ConfirmPassword"] = Password
    };

    private static Dictionary<string, string> LoginFields(string email, string password) => new()
    {
        ["_handler"] = "login",
        ["Input.Email"] = email,
        ["Input.Password"] = password
    };

    /// <summary>
    /// Posts a form like a browser: fetch the page, take its antiforgery token, then post.
    /// </summary>
    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string path, Dictionary<string, string> fields)
    {
        var page = await client.GetStringAsync(path);
        fields["__RequestVerificationToken"] = ExtractAntiforgeryToken(page);

        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(path, content);
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        var input = Regex.Match(html, "<input[^>]*__RequestVerificationToken[^>]*>").Value;
        var token = Regex.Match(input, "value=\"([^\"]+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(token), "No antiforgery token found in the page.");
        return token;
    }

    private static async Task EnsureRolesAsync(WebApplicationFactory<Program> factory)
    {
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

    private static async Task CreateUserAsync(WebApplicationFactory<Program> factory, string email, bool isActive = true)
    {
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
            CreatedAt = DateTimeOffset.UtcNow
        };

        var result = await userManager.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(error => error.Description)));
    }

    private static async Task DeleteUserAsync(WebApplicationFactory<Program> factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        if (user is not null)
        {
            await userManager.DeleteAsync(user);
        }
    }
}
