using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class TicketFilterTests
{
    [Fact]
    public async Task Filters_and_pagination_match_the_query()
    {
        using var factory = new WebApplicationFactory<Program>();
        var email = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(factory, email, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            var hardware = await TestTickets.CategoryIdByNameAsync(factory, "Hardware");
            var software = await TestTickets.CategoryIdByNameAsync(factory, "Software");
            var network = await TestTickets.CategoryIdByNameAsync(factory, "Network");

            var printer = await CreateTicketAsync(factory, email, hardware, "Printer is broken");
            var laptop = await CreateTicketAsync(factory, email, software, "Laptop screen flickers");
            var outage = await CreateTicketAsync(factory, email, network, "Network outage in office");

            await TestTickets.UpdateAsync(factory, printer.Id, ticket => ticket.Priority = Priority.Urgent);
            await TestTickets.UpdateAsync(factory, laptop.Id, ticket =>
            {
                ticket.Priority = Priority.High;
                ticket.Status = TicketStatus.InProgress;
                ticket.AssigneeId = agentId;
            });
            await TestTickets.UpdateAsync(factory, outage.Id, ticket =>
            {
                ticket.Priority = Priority.Low;
                ticket.Status = TicketStatus.Closed;
            });

            using var client = factory.CreateClient();
            await TestApi.AuthenticateAsync(client, email);

            var search = await GetListAsync(client, "?search=PRINTER");
            Assert.Single(search.Items);
            Assert.Equal(printer.Id, search.Items[0].Id);

            var category = await GetListAsync(client, $"?category={software}");
            Assert.Single(category.Items);
            Assert.Equal(laptop.Id, category.Items[0].Id);

            var status = await GetListAsync(client, "?status=InProgress");
            Assert.Single(status.Items);
            Assert.Equal(laptop.Id, status.Items[0].Id);

            var priority = await GetListAsync(client, "?priority=Urgent");
            Assert.Single(priority.Items);
            Assert.Equal(printer.Id, priority.Items[0].Id);

            var assignee = await GetListAsync(client, $"?assignee={agentId}");
            Assert.Single(assignee.Items);
            Assert.Equal(laptop.Id, assignee.Items[0].Id);

            var firstPage = await GetListAsync(client, "?page=1&pageSize=2");
            Assert.Equal(3, firstPage.TotalCount);
            Assert.Equal(2, firstPage.TotalPages);
            Assert.Equal(2, firstPage.Items.Count);
            Assert.Equal(2, firstPage.PageSize);

            var secondPage = await GetListAsync(client, "?page=2&pageSize=2");
            Assert.Single(secondPage.Items);

            var clamped = await GetListAsync(client, "?pageSize=1000");
            Assert.Equal(TicketQuery.MaxPageSize, clamped.PageSize);

            var noMatch = await GetListAsync(client, "?search=printer&status=Closed");
            Assert.Empty(noMatch.Items);

            var wildcard = await GetListAsync(client, "?search=%25");
            Assert.Empty(wildcard.Items);
            Assert.Equal(0, wildcard.TotalCount);

            var beyondLastPage = await GetListAsync(client, "?page=999999999&pageSize=20");
            Assert.Empty(beyondLastPage.Items);
            Assert.Equal(3, beyondLastPage.TotalCount);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, email);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Ticket_page_uses_the_same_search_and_filters()
    {
        using var factory = new WebApplicationFactory<Program>();
        var email = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(factory, email, roles: [RoleNames.Customer]);

        try
        {
            var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);
            await CreateTicketAsync(factory, email, categoryId, "Printer is broken");
            await CreateTicketAsync(factory, email, categoryId, "Laptop screen flickers");

            using var client = TestBrowser.CreateClient(factory);
            var login = await TestBrowser.PostFormAsync(client, "/login", new Dictionary<string, string>
            {
                ["_handler"] = "login",
                ["Input.Email"] = email,
                ["Input.Password"] = TestIdentity.Password
            });
            Assert.Equal(System.Net.HttpStatusCode.Redirect, login.StatusCode);

            var page = await client.GetStringAsync("/tickets?search=printer&status=New&priority=Normal");

            Assert.Contains("Printer is broken", page);
            Assert.DoesNotContain("Laptop screen flickers", page);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Customer_search_cannot_leak_another_customers_ticket()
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
            var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);
            await CreateTicketAsync(factory, secondEmail, categoryId, "Secret printer problem");

            using var client = factory.CreateClient();
            await TestApi.AuthenticateAsync(client, firstEmail);

            var list = await GetListAsync(client, "?search=secret");

            Assert.Empty(list.Items);
            Assert.Equal(0, list.TotalCount);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, firstCustomerId);
            await TestTickets.DeleteForCustomerAsync(factory, secondCustomerId);
            await TestIdentity.DeleteUserAsync(factory, firstEmail);
            await TestIdentity.DeleteUserAsync(factory, secondEmail);
        }
    }

    private static async Task<TicketListResult> GetListAsync(HttpClient client, string query)
    {
        var list = await client.GetFromJsonAsync<TicketListResult>($"/api/v1/tickets{query}");
        Assert.NotNull(list);
        return list;
    }

    private static async Task<TicketResponse> CreateTicketAsync(
        WebApplicationFactory<Program> factory,
        string email,
        Guid categoryId,
        string title)
    {
        using var client = factory.CreateClient();
        await TestApi.AuthenticateAsync(client, email);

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

    private sealed record TicketResponse(Guid Id, long Number, string Title);
}
