using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class CategoryPageTests
{
    private const string PagePath = "/admin/categories";

    [Fact]
    public async Task Admin_creates_renames_and_toggles_a_category_from_the_page()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var adminEmail = TestIdentity.UniqueEmail();
        var name = $"Page {Guid.NewGuid():N}";
        var newName = $"Renamed {Guid.NewGuid():N}";
        Guid? categoryId = null;
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);

        try
        {
            await LoginAsync(client, adminEmail);
            Assert.Contains("Manage categories", await client.GetStringAsync(PagePath));

            var create = await TestBrowser.PostFormAsync(client, PagePath, new Dictionary<string, string>
            {
                ["_handler"] = "create-category",
                ["NewCategory.Name"] = name
            });
            Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);

            var category = await TestCategories.FindByNameAsync(factory, name);
            Assert.NotNull(category);
            categoryId = category.Id;
            Assert.True(category.IsActive);

            var rename = await TestBrowser.PostFormAsync(client, PagePath, new Dictionary<string, string>
            {
                ["_handler"] = "rename-category",
                ["RenameCategory.Id"] = category.Id.ToString(),
                ["RenameCategory.Name"] = newName
            });
            Assert.Equal(HttpStatusCode.Redirect, rename.StatusCode);
            Assert.Equal(newName, (await TestCategories.FindAsync(factory, category.Id))!.Name);

            var toggle = await PostToggleAsync(client, category.Id);
            Assert.Equal(HttpStatusCode.Redirect, toggle.StatusCode);
            Assert.False((await TestCategories.FindAsync(factory, category.Id))!.IsActive);
        }
        finally
        {
            if (categoryId is { } id)
            {
                await TestCategories.DeleteAsync(factory, id);
            }

            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    [Fact]
    public async Task Customer_cannot_open_the_category_admin_page()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email, roles: [RoleNames.Customer]);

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

    private static async Task<HttpResponseMessage> PostToggleAsync(HttpClient client, Guid categoryId)
    {
        var page = await client.GetStringAsync(PagePath);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = TestBrowser.ExtractAntiforgeryToken(page)
        });
        return await client.PostAsync($"{PagePath}/{categoryId}/toggle", content);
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
