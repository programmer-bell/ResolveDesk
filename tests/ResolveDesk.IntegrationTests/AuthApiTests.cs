using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.IntegrationTests;

public class AuthApiTests
{
    private const string TokenPath = "/api/v1/auth/token";

    [Fact]
    public async Task Token_returns_a_jwt_for_valid_credentials()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email, roles: ["Customer"]);

        try
        {
            var response = await PostTokenAsync(client, email, TestIdentity.Password);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
            Assert.NotNull(token);
            Assert.Equal("Bearer", token.TokenType);
            Assert.True(token.ExpiresAt > DateTimeOffset.UtcNow);
            Assert.False(string.IsNullOrWhiteSpace(token.AccessToken));

            var parts = token.AccessToken.Split('.');
            Assert.Equal(3, parts.Length);

            var payload = DecodePayload(parts[1]);
            Assert.Equal(email, payload.GetProperty("email").GetString());
            Assert.Contains("Customer", ReadRoles(payload));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Token_is_rejected_for_wrong_password()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email);

        try
        {
            var response = await PostTokenAsync(client, email, "WrongPassword123!");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Token_is_rejected_for_unknown_email()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        var response = await PostTokenAsync(client, "nobody@example.com", TestIdentity.Password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_is_rejected_for_inactive_user()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email, isActive: false);

        try
        {
            var response = await PostTokenAsync(client, email, TestIdentity.Password);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Token_is_rejected_after_repeated_failures_lock_the_account()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email);

        try
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await PostTokenAsync(client, email, "WrongPassword123!");
            }

            // Without lockout the correct password would still sign in.
            var response = await PostTokenAsync(client, email, TestIdentity.Password);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Token_endpoint_is_rate_limited()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:AuthPermitLimit"] = "2",
                    ["RateLimiting:AuthWindowSeconds"] = "60"
                })));
        using var client = factory.CreateClient();

        var first = await PostTokenAsync(client, "nobody@example.com", "WrongPassword123!");
        var second = await PostTokenAsync(client, "nobody@example.com", "WrongPassword123!");
        var third = await PostTokenAsync(client, "nobody@example.com", "WrongPassword123!");

        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }

    [Fact]
    public async Task Register_creates_a_customer_account()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.EnsureRolesAsync(factory);

        try
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/register",
                new { email, password = TestIdentity.Password, displayName = "API User" });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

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
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email);

        try
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/register",
                new { email, password = TestIdentity.Password, displayName = "API User" });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Register_rejects_a_weak_password()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.EnsureRolesAsync(factory);

        try
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/register",
                new { email, password = "short", displayName = "API User" });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            await using var scope = factory.Services.CreateAsyncScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Null(await userManager.FindByEmailAsync(email));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Register_rejects_a_display_name_longer_than_the_database_column()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.EnsureRolesAsync(factory);

        try
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/register",
                new { email, password = TestIdentity.Password, displayName = new string('x', 101) });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            await using var scope = factory.Services.CreateAsyncScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Null(await userManager.FindByEmailAsync(email));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    private static async Task<HttpResponseMessage> PostTokenAsync(HttpClient client, string email, string password)
    {
        var content = new StringContent(
            JsonSerializer.Serialize(new { email, password }), Encoding.UTF8, "application/json");
        return await client.PostAsync(TokenPath, content);
    }

    private static JsonElement DecodePayload(string payload)
    {
        var padded = payload.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static IEnumerable<string?> ReadRoles(JsonElement payload)
    {
        var role = payload.GetProperty("role");
        return role.ValueKind == JsonValueKind.Array
            ? role.EnumerateArray().Select(value => value.GetString())
            : [role.GetString()];
    }

    private sealed record TokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt);
}
