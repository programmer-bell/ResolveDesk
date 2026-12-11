using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class TicketVisibilityTests
{
    [Fact]
    public async Task Customers_only_see_their_own_tickets_in_the_list_and_detail()
    {
        using var factory = new WebApplicationFactory<Program>();
        var firstEmail = TestIdentity.UniqueEmail();
        var secondEmail = TestIdentity.UniqueEmail();
        var firstCustomerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, firstEmail, roles: [RoleNames.Customer]);
        var secondCustomerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, secondEmail, roles: [RoleNames.Customer]);

        try
        {
            var firstTicket = await CreateTicketAsync(factory, firstEmail, "First customer printer");
            var secondTicket = await CreateTicketAsync(factory, secondEmail, "Second customer laptop");

            using var firstClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(firstClient, firstEmail);

            var list = await firstClient.GetFromJsonAsync<TicketListResult>("/api/v1/tickets");
            Assert.NotNull(list);
            Assert.Contains(list.Items, ticket => ticket.Id == firstTicket.Id);
            Assert.DoesNotContain(list.Items, ticket => ticket.Id == secondTicket.Id);

            var ownDetail = await firstClient.GetAsync($"/api/v1/tickets/{firstTicket.Id}");
            Assert.Equal(HttpStatusCode.OK, ownDetail.StatusCode);

            var otherDetail = await firstClient.GetAsync($"/api/v1/tickets/{secondTicket.Id}");
            Assert.Equal(HttpStatusCode.NotFound, otherDetail.StatusCode);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, firstCustomerId);
            await TestTickets.DeleteForCustomerAsync(factory, secondCustomerId);
            await TestIdentity.DeleteUserAsync(factory, firstEmail);
            await TestIdentity.DeleteUserAsync(factory, secondEmail);
        }
    }

    [Fact]
    public async Task Agents_see_every_ticket()
    {
        using var factory = new WebApplicationFactory<Program>();
        var firstEmail = TestIdentity.UniqueEmail();
        var secondEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var firstCustomerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, firstEmail, roles: [RoleNames.Customer]);
        var secondCustomerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, secondEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            var firstTicket = await CreateTicketAsync(factory, firstEmail, "First customer printer");
            var secondTicket = await CreateTicketAsync(factory, secondEmail, "Second customer laptop");

            using var agentClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(agentClient, agentEmail);

            var list = await agentClient.GetFromJsonAsync<TicketListResult>("/api/v1/tickets");
            Assert.NotNull(list);
            Assert.Contains(list.Items, ticket => ticket.Id == firstTicket.Id);
            Assert.Contains(list.Items, ticket => ticket.Id == secondTicket.Id);

            var detail = await agentClient.GetAsync($"/api/v1/tickets/{secondTicket.Id}");
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, firstCustomerId);
            await TestTickets.DeleteForCustomerAsync(factory, secondCustomerId);
            await TestIdentity.DeleteUserAsync(factory, firstEmail);
            await TestIdentity.DeleteUserAsync(factory, secondEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Anonymous_cannot_list_or_read_tickets()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        var list = await client.GetAsync("/api/v1/tickets");
        var detail = await client.GetAsync($"/api/v1/tickets/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, detail.StatusCode);
    }

    [Fact]
    public async Task Ticket_pages_hide_other_customers_tickets()
    {
        using var factory = new WebApplicationFactory<Program>();
        var firstEmail = TestIdentity.UniqueEmail();
        var secondEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var firstCustomerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, firstEmail, roles: [RoleNames.Customer]);
        var secondCustomerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, secondEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            await CreateTicketAsync(factory, firstEmail, "First customer printer");
            var secondTicket = await CreateTicketAsync(factory, secondEmail, "Second customer laptop");

            using var firstClient = TestBrowser.CreateClient(factory);
            await LoginAsync(firstClient, firstEmail);

            var list = await firstClient.GetStringAsync("/tickets");
            Assert.Contains("First customer printer", list);
            Assert.DoesNotContain("Second customer laptop", list);

            var otherDetail = await firstClient.GetStringAsync($"/tickets/{secondTicket.Id}");
            Assert.Contains("Ticket not found", otherDetail);
            Assert.DoesNotContain("Second customer laptop", otherDetail);

            using var agentClient = TestBrowser.CreateClient(factory);
            await LoginAsync(agentClient, agentEmail);
            var agentDetail = await agentClient.GetStringAsync($"/tickets/{secondTicket.Id}");
            Assert.Contains("Second customer laptop", agentDetail);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, firstCustomerId);
            await TestTickets.DeleteForCustomerAsync(factory, secondCustomerId);
            await TestIdentity.DeleteUserAsync(factory, firstEmail);
            await TestIdentity.DeleteUserAsync(factory, secondEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    private static async Task<TicketResponse> CreateTicketAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string title)
    {
        using var client = factory.CreateClient();
        await TestApi.AuthenticateAsync(client, email);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        var response = await client.PostAsJsonAsync("/api/v1/tickets", new
        {
            categoryId,
            title,
            description = "A description long enough to pass validation."
        });
        response.EnsureSuccessStatusCode();

        var ticket = await response.Content.ReadFromJsonAsync<TicketResponse>();
        Assert.NotNull(ticket);
        return ticket;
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

    private sealed record TicketResponse(Guid Id, long Number, string Title);
}
