using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class TicketApiTests
{
    private const string TicketsPath = "/api/v1/tickets";

    [Fact]
    public async Task Customer_creates_a_ticket()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(factory, email, roles: [RoleNames.Customer]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            await TestApi.AuthenticateAsync(client, email);

            var response = await client.PostAsJsonAsync(TicketsPath, new
            {
                categoryId,
                title = "Printer is broken",
                description = "The office printer refuses to print anything.",
                priority = Priority.Urgent
            });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var created = await response.Content.ReadFromJsonAsync<TicketResponse>();
            Assert.NotNull(created);
            Assert.True(created.Number >= 1001);
            Assert.Equal(TicketStatus.New, created.Status);
            Assert.Equal(Priority.Normal, created.Priority);

            var ticket = await TestTickets.FindAsync(factory, created.Id);
            Assert.NotNull(ticket);
            Assert.Equal(customerId, ticket.CustomerId);
            Assert.Equal(categoryId, ticket.CategoryId);
            Assert.Null(ticket.AssigneeId);
            Assert.Equal(created.Number, ticket.Number);
            Assert.Equal(ticket.CreatedAt.AddHours(8), ticket.FirstResponseDueAt);
            Assert.Equal(ticket.CreatedAt.AddHours(72), ticket.ResolutionDueAt);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Anonymous_cannot_create_a_ticket()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        var response = await client.PostAsJsonAsync(TicketsPath, new
        {
            categoryId,
            title = "Printer is broken",
            description = "The office printer refuses to print anything."
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Agent_cannot_create_a_ticket()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email, roles: [RoleNames.Agent]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            await TestApi.AuthenticateAsync(client, email);

            var response = await client.PostAsJsonAsync(TicketsPath, new
            {
                categoryId,
                title = "Printer is broken",
                description = "The office printer refuses to print anything."
            });

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Customer_cannot_create_a_ticket_with_invalid_text()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(factory, email, roles: [RoleNames.Customer]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            await TestApi.AuthenticateAsync(client, email);

            var response = await client.PostAsJsonAsync(TicketsPath, new
            {
                categoryId,
                title = "bad",
                description = "short"
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Null(await TestTickets.FindByCustomerAsync(factory, customerId));
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Customer_cannot_create_a_ticket_in_an_unknown_category()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();
        var email = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(factory, email, roles: [RoleNames.Customer]);

        try
        {
            await TestApi.AuthenticateAsync(client, email);

            var response = await client.PostAsJsonAsync(TicketsPath, new
            {
                categoryId = Guid.NewGuid(),
                title = "Printer is broken",
                description = "The office printer refuses to print anything."
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Customer_creates_a_ticket_from_the_page()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = TestBrowser.CreateClient(factory);
        var email = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(factory, email, roles: [RoleNames.Customer]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            var login = await TestBrowser.PostFormAsync(client, "/login", new Dictionary<string, string>
            {
                ["_handler"] = "login",
                ["Input.Email"] = email,
                ["Input.Password"] = TestIdentity.Password
            });
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

            var response = await TestBrowser.PostFormAsync(client, "/tickets/new", new Dictionary<string, string>
            {
                ["_handler"] = "create-ticket",
                ["Input.Title"] = "Printer is broken",
                ["Input.CategoryId"] = categoryId.ToString(),
                ["Input.Description"] = "The office printer refuses to print anything."
            });

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

            var ticket = await TestTickets.FindByCustomerAsync(factory, customerId);
            Assert.NotNull(ticket);
            Assert.Equal("Printer is broken", ticket.Title);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    private sealed record TicketResponse(
        Guid Id,
        long Number,
        string Title,
        TicketStatus Status,
        Priority Priority);
}
