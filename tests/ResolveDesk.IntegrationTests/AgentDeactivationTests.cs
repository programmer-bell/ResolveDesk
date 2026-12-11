using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class AgentDeactivationTests
{
    [Fact]
    public async Task Deactivating_an_agent_returns_unfinished_tickets_to_new_unassigned()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var adminEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);

        try
        {
            var unfinished = await CreateTicketAsync(factory, customerEmail);
            await TestTickets.UpdateAsync(factory, unfinished, ticket =>
            {
                ticket.Status = TicketStatus.InProgress;
                ticket.AssigneeId = agentId;
            });

            var closed = await CreateTicketAsync(factory, customerEmail);
            await TestTickets.UpdateAsync(factory, closed, ticket =>
            {
                ticket.Status = TicketStatus.Closed;
                ticket.AssigneeId = agentId;
            });

            using var adminClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(adminClient, adminEmail);
            var response = await adminClient.PutAsJsonAsync($"/api/v1/users/{agentId}", new
            {
                displayName = "Agent",
                isActive = false
            });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

            var unfinishedStored = await TestTickets.FindAsync(factory, unfinished);
            Assert.NotNull(unfinishedStored);
            Assert.Equal(TicketStatus.New, unfinishedStored.Status);
            Assert.Null(unfinishedStored.AssigneeId);

            var closedStored = await TestTickets.FindAsync(factory, closed);
            Assert.NotNull(closedStored);
            Assert.Equal(TicketStatus.Closed, closedStored.Status);
            Assert.Equal(agentId, closedStored.AssigneeId);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    private static async Task<Guid> CreateTicketAsync(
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
        return ticket.Id;
    }

    private sealed record TicketResponse(Guid Id, long Number, string Title);
}
