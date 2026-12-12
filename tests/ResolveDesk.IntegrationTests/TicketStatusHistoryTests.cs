using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class TicketStatusHistoryTests
{
    [Fact]
    public async Task Agent_moves_status_and_history_records_it()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            var ticket = await CreateTicketAsync(factory, customerEmail);
            using var agentClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(agentClient, agentEmail);

            Assert.Equal(HttpStatusCode.NoContent,
                (await agentClient.PostAsync($"/api/v1/tickets/{ticket.Id}/claim", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,
                (await PostStatusAsync(agentClient, ticket.Id, TicketStatus.InProgress)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,
                (await PostStatusAsync(agentClient, ticket.Id, TicketStatus.WaitingOnCustomer)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,
                (await PostStatusAsync(agentClient, ticket.Id, TicketStatus.InProgress)).StatusCode);

            var resolve = await PostStatusAsync(agentClient, ticket.Id, TicketStatus.Resolved);
            Assert.Equal(HttpStatusCode.Conflict, resolve.StatusCode);

            var events = await agentClient.GetFromJsonAsync<List<TicketEventDto>>(
                $"/api/v1/tickets/{ticket.Id}/events");
            Assert.NotNull(events);
            Assert.Contains(events, ticketEvent => ticketEvent.Type == TicketEventType.Claimed);
            Assert.Contains(events, ticketEvent =>
                ticketEvent.Type == TicketEventType.StatusChanged
                && ticketEvent.NewValue == nameof(TicketStatus.WaitingOnCustomer));
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Agent_can_resolve_once_a_public_reply_exists()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            var ticket = await CreateTicketAsync(factory, customerEmail);
            using var agentClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(agentClient, agentEmail);
            await agentClient.PostAsync($"/api/v1/tickets/{ticket.Id}/claim", null);
            await PostStatusAsync(agentClient, ticket.Id, TicketStatus.InProgress);

            var blocked = await PostStatusAsync(agentClient, ticket.Id, TicketStatus.Resolved);
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

            await agentClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket.Id}/comments", new { body = "Replaced the toner." });
            var resolve = await PostStatusAsync(agentClient, ticket.Id, TicketStatus.Resolved);

            Assert.Equal(HttpStatusCode.NoContent, resolve.StatusCode);
            var stored = await TestTickets.FindAsync(factory, ticket.Id);
            Assert.NotNull(stored);
            Assert.Equal(TicketStatus.Resolved, stored.Status);
            Assert.NotNull(stored.ResolvedAt);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Customer_closes_and_reopens_own_ticket_and_cannot_read_history()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var otherEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var otherId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, otherEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            var ticket = await CreateTicketAsync(factory, customerEmail);
            using var customerClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(customerClient, customerEmail);

            var history = await customerClient.GetAsync($"/api/v1/tickets/{ticket.Id}/events");
            Assert.Equal(HttpStatusCode.Forbidden, history.StatusCode);

            var close = await PostStatusAsync(customerClient, ticket.Id, TicketStatus.Closed);
            Assert.Equal(HttpStatusCode.NoContent, close.StatusCode);
            var stored = await TestTickets.FindAsync(factory, ticket.Id);
            Assert.NotNull(stored);
            Assert.Equal(TicketStatus.Closed, stored.Status);

            var reopenClosed = await PostStatusAsync(customerClient, ticket.Id, TicketStatus.InProgress);
            Assert.Equal(HttpStatusCode.Conflict, reopenClosed.StatusCode);

            var second = await CreateTicketAsync(factory, customerEmail);
            await TestTickets.UpdateAsync(factory, second.Id, candidate =>
            {
                candidate.Status = TicketStatus.Resolved;
                candidate.AssigneeId = agentId;
                candidate.ResolvedAt = DateTimeOffset.UtcNow;
            });
            var reopen = await PostStatusAsync(customerClient, second.Id, TicketStatus.InProgress);
            Assert.Equal(HttpStatusCode.NoContent, reopen.StatusCode);

            using var otherClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(otherClient, otherEmail);
            var someoneElses = await PostStatusAsync(otherClient, second.Id, TicketStatus.Closed);
            Assert.Equal(HttpStatusCode.NotFound, someoneElses.StatusCode);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestTickets.DeleteForCustomerAsync(factory, otherId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, otherEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    private static Task<HttpResponseMessage> PostStatusAsync(
        HttpClient client, Guid ticketId, TicketStatus status) =>
        client.PostAsJsonAsync($"/api/v1/tickets/{ticketId}/status", new { status });

    private static async Task<TicketResponse> CreateTicketAsync(
        WebApplicationFactory<Program> factory,
        string email)
    {
        using var client = factory.CreateClient();
        await TestApi.AuthenticateAsync(client, email);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        var response = await client.PostAsJsonAsync("/api/v1/tickets", new
        {
            categoryId,
            title = "Printer is broken",
            description = "The office printer refuses to print anything."
        });
        response.EnsureSuccessStatusCode();

        var ticket = await response.Content.ReadFromJsonAsync<TicketResponse>();
        Assert.NotNull(ticket);
        return ticket;
    }

    private sealed record TicketResponse(Guid Id, long Number, string Title);
}
