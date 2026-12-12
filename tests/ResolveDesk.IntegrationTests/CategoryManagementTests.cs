using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Application.Categories;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class CategoryManagementTests
{
    private const string CategoriesPath = "/api/v1/categories";

    [Fact]
    public async Task Admin_creates_and_updates_a_category()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var adminEmail = TestIdentity.UniqueEmail();
        var name = UniqueName();
        var newName = UniqueName();
        Guid? categoryId = null;
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);

        try
        {
            await TestApi.AuthenticateAsync(client, adminEmail);

            var createResponse = await client.PostAsJsonAsync(CategoriesPath, new { name });
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

            var created = await createResponse.Content.ReadFromJsonAsync<CategoryResponse>();
            Assert.NotNull(created);
            categoryId = created.Id;
            Assert.Equal(name, created.Name);
            Assert.True(created.IsActive);

            var active = await client.GetFromJsonAsync<List<CategorySummary>>(CategoriesPath);
            Assert.NotNull(active);
            Assert.Contains(active, category => category.Id == created.Id);

            var byId = await client.GetFromJsonAsync<CategorySummary>($"{CategoriesPath}/{created.Id}");
            Assert.NotNull(byId);
            Assert.Equal(created.Id, byId.Id);
            Assert.Equal(name, byId.Name);
            Assert.Equal(HttpStatusCode.NotFound,
                (await client.GetAsync($"{CategoriesPath}/{Guid.CreateVersion7()}")).StatusCode);

            var updateResponse = await client.PutAsJsonAsync(
                $"{CategoriesPath}/{created.Id}",
                new { name = newName, isActive = false });
            Assert.Equal(HttpStatusCode.NoContent, updateResponse.StatusCode);

            active = await client.GetFromJsonAsync<List<CategorySummary>>(CategoriesPath);
            Assert.NotNull(active);
            Assert.DoesNotContain(active, category => category.Id == created.Id);

            var stored = await TestCategories.FindAsync(factory, created.Id);
            Assert.NotNull(stored);
            Assert.Equal(newName, stored.Name);
            Assert.False(stored.IsActive);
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
    public async Task Only_admins_can_manage_categories()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var anonymousClient = factory.CreateClient();
        var customerEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, customerEmail, roles: [RoleNames.Customer]);

        try
        {
            var anonymous = await anonymousClient.PostAsJsonAsync(
                CategoriesPath, new { name = UniqueName() });
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            using var customerClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(customerClient, customerEmail);

            var create = await customerClient.PostAsJsonAsync(
                CategoriesPath, new { name = UniqueName() });
            Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

            var update = await customerClient.PutAsJsonAsync(
                $"{CategoriesPath}/{Guid.NewGuid()}", new { name = UniqueName(), isActive = false });
            Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);

            var list = await anonymousClient.GetAsync(CategoriesPath);
            Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
        }
    }

    [Fact]
    public async Task Invalid_and_duplicate_names_are_rejected()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var adminEmail = TestIdentity.UniqueEmail();
        var name = UniqueName();
        Guid? categoryId = null;
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);

        try
        {
            await TestApi.AuthenticateAsync(client, adminEmail);

            var first = await client.PostAsJsonAsync(CategoriesPath, new { name });
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            var created = await first.Content.ReadFromJsonAsync<CategoryResponse>();
            Assert.NotNull(created);
            categoryId = created.Id;

            var duplicate = await client.PostAsJsonAsync(
                CategoriesPath, new { name = name.ToUpperInvariant() });
            Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

            var invalid = await client.PostAsJsonAsync(CategoriesPath, new { name = "   " });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

            var blankRename = await client.PutAsJsonAsync(
                $"{CategoriesPath}/{created.Id}", new { name = "", isActive = true });
            Assert.Equal(HttpStatusCode.BadRequest, blankRename.StatusCode);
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

    private static string UniqueName() => $"Test {Guid.NewGuid():N}";

    private sealed record CategoryResponse(Guid Id, string Name, bool IsActive);
}
