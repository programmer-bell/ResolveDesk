using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.IntegrationTests;

public class UserManagementTests
{
    private const string UsersPath = "/api/v1/users";

    [Fact]
    public async Task Admin_creates_an_agent()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var adminEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);

        try
        {
            await AuthenticateAsync(client, adminEmail);

            var response = await client.PostAsJsonAsync(UsersPath,
                new { email = agentEmail, password = TestIdentity.Password, displayName = "New Agent" });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            await using var scope = factory.Services.CreateAsyncScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var agent = await userManager.FindByEmailAsync(agentEmail);
            Assert.NotNull(agent);
            Assert.True(await userManager.IsInRoleAsync(agent, RoleNames.Agent));
            Assert.False(await userManager.IsInRoleAsync(agent, RoleNames.Customer));

            var fetched = await client.GetFromJsonAsync<ResolveDesk.Application.Users.AgentSummary>(
                $"{UsersPath}/{agent.Id}");
            Assert.NotNull(fetched);
            Assert.Equal(agent.Id, fetched.Id);
            Assert.Equal(agentEmail, fetched.Email);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    [Fact]
    public async Task Anonymous_cannot_create_an_agent()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(UsersPath,
            new { email = TestIdentity.UniqueEmail(), password = TestIdentity.Password, displayName = "New Agent" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Customer_cannot_create_an_agent()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var customerEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, customerEmail, roles: [RoleNames.Customer]);

        try
        {
            await AuthenticateAsync(client, customerEmail);

            var response = await client.PostAsJsonAsync(UsersPath,
                new { email = TestIdentity.UniqueEmail(), password = TestIdentity.Password, displayName = "New Agent" });

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
        }
    }

    [Fact]
    public async Task Admin_deactivates_an_agent()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var adminEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            var agentId = await GetUserIdAsync(factory, agentEmail);
            await AuthenticateAsync(client, adminEmail);

            using var agentClient = factory.CreateClient();
            await AuthenticateAsync(agentClient, agentEmail);
            Assert.Equal(HttpStatusCode.OK, (await agentClient.GetAsync("/api/v1/tickets")).StatusCode);

            var response = await client.PutAsJsonAsync($"{UsersPath}/{agentId}",
                new { displayName = "Renamed Agent", isActive = false });

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

            await using var scope = factory.Services.CreateAsyncScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var agent = await userManager.FindByIdAsync(agentId.ToString());
            Assert.NotNull(agent);
            Assert.False(agent.IsActive);

            // The previously issued token stops working immediately, not just at expiry.
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await agentClient.GetAsync("/api/v1/tickets")).StatusCode);

            // A deactivated agent cannot obtain a new token.
            var tokenResponse = await agentClient.PostAsJsonAsync("/api/v1/auth/token",
                new { email = agentEmail, password = TestIdentity.Password });
            Assert.Equal(HttpStatusCode.Unauthorized, tokenResponse.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    [Fact]
    public async Task Customer_cannot_update_an_agent()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, customerEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            var agentId = await GetUserIdAsync(factory, agentEmail);
            await AuthenticateAsync(client, customerEmail);

            var response = await client.PutAsJsonAsync($"{UsersPath}/{agentId}",
                new { displayName = "Hijacked", isActive = false });

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
        }
    }

    [Fact]
    public async Task Admin_cannot_update_a_user_who_is_not_an_agent()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var adminEmail = TestIdentity.UniqueEmail();
        var customerEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);
        await TestIdentity.CreateUserAsync(factory, customerEmail, roles: [RoleNames.Customer]);

        try
        {
            var customerId = await GetUserIdAsync(factory, customerEmail);
            await AuthenticateAsync(client, adminEmail);

            var response = await client.PutAsJsonAsync($"{UsersPath}/{customerId}",
                new { displayName = "Not An Agent", isActive = false });

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    private static async Task AuthenticateAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/token",
            new { email, password = TestIdentity.Password });
        response.EnsureSuccessStatusCode();

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
    }

    private static async Task<Guid> GetUserIdAsync(WebApplicationFactory<Program> factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        return user.Id;
    }

    private sealed record TokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt);
}
