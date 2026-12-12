using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

public class TicketWorkflowApiTests
{
    [Fact]
    public async Task Agent_claims_and_admin_assigns_a_ticket()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var otherAgentEmail = TestIdentity.UniqueEmail();
        var adminEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);
        var otherAgentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, otherAgentEmail, roles: [RoleNames.Agent]);
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);

        try
        {
            var first = await CreateTicketAsync(factory, customerEmail);
            using var agentClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(agentClient, agentEmail);

            var claim = await agentClient.PostAsync($"/api/v1/tickets/{first.Id}/claim", null);
            Assert.Equal(HttpStatusCode.NoContent, claim.StatusCode);
            var stored = await TestTickets.FindAsync(factory, first.Id);
            Assert.NotNull(stored);
            Assert.Equal(agentId, stored.AssigneeId);
            Assert.Equal(TicketStatus.Assigned, stored.Status);

            using var otherClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(otherClient, otherAgentEmail);
            var secondClaim = await otherClient.PostAsync($"/api/v1/tickets/{first.Id}/claim", null);
            Assert.Equal(HttpStatusCode.Conflict, secondClaim.StatusCode);

            var second = await CreateTicketAsync(factory, customerEmail);
            using var adminClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(adminClient, adminEmail);
            var assign = await adminClient.PutAsJsonAsync(
                $"/api/v1/tickets/{second.Id}/assignee", new { assigneeId = otherAgentId });
            Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);
            stored = await TestTickets.FindAsync(factory, second.Id);
            Assert.NotNull(stored);
            Assert.Equal(otherAgentId, stored.AssigneeId);
            Assert.Equal(TicketStatus.Assigned, stored.Status);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, otherAgentEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    [Fact]
    public async Task Customers_cannot_claim_and_tickets_cannot_be_assigned_to_customers()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var adminEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);

        try
        {
            var ticket = await CreateTicketAsync(factory, customerEmail);
            using var customerClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(customerClient, customerEmail);
            var claim = await customerClient.PostAsync($"/api/v1/tickets/{ticket.Id}/claim", null);
            Assert.Equal(HttpStatusCode.Forbidden, claim.StatusCode);

            using var adminClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(adminClient, adminEmail);
            var assign = await adminClient.PutAsJsonAsync(
                $"/api/v1/tickets/{ticket.Id}/assignee", new { assigneeId = customerId });
            Assert.Equal(HttpStatusCode.BadRequest, assign.StatusCode);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    [Fact]
    public async Task Parallel_claims_produce_exactly_one_winner()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var otherAgentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);
        var otherAgentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, otherAgentEmail, roles: [RoleNames.Agent]);

        try
        {
            var ticket = await CreateTicketAsync(factory, customerEmail);
            using var firstClient = factory.CreateClient();
            using var secondClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(firstClient, agentEmail);
            await TestApi.AuthenticateAsync(secondClient, otherAgentEmail);

            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task<HttpResponseMessage> ClaimAsync(HttpClient client)
            {
                await start.Task;
                return await client.PostAsync($"/api/v1/tickets/{ticket.Id}/claim", null);
            }

            var claims = Task.WhenAll(ClaimAsync(firstClient), ClaimAsync(secondClient));
            start.SetResult();
            var results = await claims;

            Assert.Equal(1, results.Count(result => result.StatusCode == HttpStatusCode.NoContent));
            Assert.Equal(1, results.Count(result => result.StatusCode == HttpStatusCode.Conflict));

            var stored = await TestTickets.FindAsync(factory, ticket.Id);
            Assert.NotNull(stored);
            Assert.Contains(stored.AssigneeId, new Guid?[] { agentId, otherAgentId });
            Assert.Equal(TicketStatus.Assigned, stored.Status);

            await using var scope = factory.Services.CreateAsyncScope();
            var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
            await using var context = await contextFactory.CreateDbContextAsync();
            Assert.Equal(1, await context.TicketEvents.CountAsync(ticketEvent =>
                ticketEvent.TicketId == ticket.Id && ticketEvent.Type == TicketEventType.Claimed));
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, otherAgentEmail);
        }
    }

    [Fact]
    public async Task Concurrent_updates_raise_a_concurrency_conflict()
    {
        using var factory = new WebApplicationFactory<Program>();
        var email = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, email, roles: [RoleNames.Customer]);

        try
        {
            var ticket = await CreateTicketAsync(factory, email);
            var contextFactory = factory.Services.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
            await using var firstContext = await contextFactory.CreateDbContextAsync();
            await using var secondContext = await contextFactory.CreateDbContextAsync();

            var firstCopy = await firstContext.Tickets.SingleAsync(candidate => candidate.Id == ticket.Id);
            var secondCopy = await secondContext.Tickets.SingleAsync(candidate => candidate.Id == ticket.Id);

            firstCopy.Title = "First update";
            await firstContext.SaveChangesAsync();

            secondCopy.Title = "Second update";
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
                () => secondContext.SaveChangesAsync());
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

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
