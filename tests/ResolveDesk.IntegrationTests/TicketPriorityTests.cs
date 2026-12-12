using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class TicketPriorityTests
{
    // Bearer tokens are validated against real time, so the fake "now" must be just in the past.
    // Whole seconds also match PostgreSQL's microsecond timestamp precision exactly.
    private static readonly DateTimeOffset Start =
        DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds());

    [Fact]
    public async Task Assignee_changes_priority_and_deadlines_include_paused_time()
    {
        var clock = new TestClock(Start);
        using var factory = CreateFactory(clock);
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            var ticket = await CreateTicketAsync(factory, customerEmail);
            using var agentClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(agentClient, agentEmail);

            Assert.Equal(HttpStatusCode.NoContent,
                (await agentClient.PostAsync($"/api/v1/tickets/{ticket.Id}/claim", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent,
                (await PostStatusAsync(agentClient, ticket.Id, TicketStatus.InProgress)).StatusCode);

            clock.Advance(TimeSpan.FromHours(10));
            await agentClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket.Id}/comments", new { body = "Looking into it now." });
            Assert.Equal(HttpStatusCode.NoContent,
                (await PostStatusAsync(agentClient, ticket.Id, TicketStatus.WaitingOnCustomer)).StatusCode);

            clock.Advance(TimeSpan.FromHours(3));
            Assert.Equal(HttpStatusCode.NoContent,
                (await PutPriorityAsync(agentClient, ticket.Id, Priority.Urgent)).StatusCode);

            var stored = await TestTickets.FindAsync(factory, ticket.Id);
            Assert.NotNull(stored);
            Assert.Equal(Priority.Urgent, stored.Priority);
            Assert.Equal(10800, stored.PausedSeconds);
            Assert.Equal(Start.AddHours(4), stored.FirstResponseDueAt); // 1 h target + 3 h paused
            Assert.Equal(Start.AddHours(11), stored.ResolutionDueAt); // 8 h target + 3 h paused

            var events = await agentClient.GetFromJsonAsync<List<TicketEventDto>>(
                $"/api/v1/tickets/{ticket.Id}/events");
            Assert.NotNull(events);
            Assert.Contains(events, ticketEvent =>
                ticketEvent.Type == TicketEventType.PriorityChanged
                && ticketEvent.ActorId == agentId
                && ticketEvent.OldValue == nameof(Priority.Normal)
                && ticketEvent.NewValue == nameof(Priority.Urgent));
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Only_assignee_or_admin_can_change_priority()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var otherAgentEmail = TestIdentity.UniqueEmail();
        var adminEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);
        await TestIdentity.CreateUserAsync(factory, otherAgentEmail, roles: [RoleNames.Agent]);
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);

        try
        {
            var ticket = await CreateTicketAsync(factory, customerEmail);

            using var customerClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(customerClient, customerEmail);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await PutPriorityAsync(customerClient, ticket.Id, Priority.High)).StatusCode);

            using var otherAgentClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(otherAgentClient, otherAgentEmail);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await PutPriorityAsync(otherAgentClient, ticket.Id, Priority.High)).StatusCode);

            // An admin may change an unassigned ticket's priority.
            using var adminClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(adminClient, adminEmail);
            Assert.Equal(HttpStatusCode.NoContent,
                (await PutPriorityAsync(adminClient, ticket.Id, Priority.High)).StatusCode);

            using var agentClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(agentClient, agentEmail);
            await agentClient.PostAsync($"/api/v1/tickets/{ticket.Id}/claim", null);
            Assert.Equal(HttpStatusCode.NoContent,
                (await PutPriorityAsync(agentClient, ticket.Id, Priority.Low)).StatusCode);

            // An unknown enum value cannot be stored.
            Assert.Equal(HttpStatusCode.BadRequest,
                (await PutPriorityAsync(agentClient, ticket.Id, (Priority)99)).StatusCode);

            var stored = await TestTickets.FindAsync(factory, ticket.Id);
            Assert.NotNull(stored);
            Assert.Equal(Priority.Low, stored.Priority);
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

    private static WebApplicationFactory<Program> CreateFactory(TestClock clock) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));

    private static Task<HttpResponseMessage> PutPriorityAsync(
        HttpClient client, Guid ticketId, Priority priority) =>
        client.PutAsJsonAsync($"/api/v1/tickets/{ticketId}/priority", new { priority });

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
