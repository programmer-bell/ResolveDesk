using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.IntegrationTests;

public class AdminPageTests
{
    private const string PagePath = "/admin/agents";

    [Fact]
    public async Task Anonymous_is_redirected_to_login()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);

        var response = await client.GetAsync(PagePath);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/login", response.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task Customer_is_redirected_to_access_denied()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email);

        try
        {
            await LoginAsync(client, email);

            var response = await client.GetAsync(PagePath);

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.StartsWith("/access-denied", response.Headers.Location!.AbsolutePath);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Admin_sees_the_agents_page()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email, roles: [RoleNames.Admin]);

        try
        {
            await LoginAsync(client, email);

            var response = await client.GetAsync(PagePath);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Manage agents", await response.Content.ReadAsStringAsync());
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Admin_creates_an_agent_from_the_page()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var adminEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);

        try
        {
            await LoginAsync(client, adminEmail);

            var page = await client.GetStringAsync(PagePath);
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "create-agent",
                ["NewAgent.DisplayName"] = "Page Agent",
                ["NewAgent.Email"] = agentEmail,
                ["NewAgent.Password"] = TestIdentity.Password,
                ["__RequestVerificationToken"] = TestBrowser.ExtractAntiforgeryToken(page)
            });
            var response = await client.PostAsync(PagePath, content);

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            AssertRedirectsTo(PagePath, response);

            await using var scope = factory.Services.CreateAsyncScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var agent = await userManager.FindByEmailAsync(agentEmail);
            Assert.NotNull(agent);
            Assert.True(await userManager.IsInRoleAsync(agent, RoleNames.Agent));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    [Fact]
    public async Task Admin_toggles_an_agent_from_the_page()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var adminEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            await LoginAsync(client, adminEmail);
            var agentId = await GetUserIdAsync(factory, agentEmail);

            var response = await PostToggleAsync(client, agentId);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            AssertRedirectsTo(PagePath, response);
            Assert.False(await IsActiveAsync(factory, agentId));

            response = await PostToggleAsync(client, agentId);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            AssertRedirectsTo(PagePath, response);
            Assert.True(await IsActiveAsync(factory, agentId));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    private static void AssertRedirectsTo(string expectedPath, HttpResponseMessage response)
    {
        var location = response.Headers.Location;
        Assert.NotNull(location);
        var actualPath = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        Assert.Equal(expectedPath, actualPath);
    }

    private static async Task<HttpResponseMessage> PostToggleAsync(HttpClient client, Guid agentId)
    {
        var page = await client.GetStringAsync(PagePath);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = TestBrowser.ExtractAntiforgeryToken(page)
        });
        return await client.PostAsync($"{PagePath}/{agentId}/toggle", content);
    }

    private static async Task<Guid> GetUserIdAsync(WebApplicationFactory<Program> factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        return user.Id;
    }

    private static async Task<bool> IsActiveAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(userId.ToString());
        Assert.NotNull(user);
        return user.IsActive;
    }

    private static async Task LoginAsync(HttpClient client, string email)
    {
        var response = await TestBrowser.PostFormAsync(client, "/login", new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["Input.Email"] = email,
            ["Input.Password"] = TestIdentity.Password
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }
}
