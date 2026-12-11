using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class InternalNotesTests
{
    [Fact]
    public async Task Internal_notes_are_visible_to_staff_and_hidden_from_customers()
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
            var add = await agentClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments",
                new { body = "Customer may have a bad cable.", isInternal = true });
            Assert.Equal(HttpStatusCode.NoContent, add.StatusCode);

            var staffComments = await agentClient.GetFromJsonAsync<List<TicketCommentDto>>(
                $"/api/v1/tickets/{ticket}/comments");
            Assert.NotNull(staffComments);
            var note = Assert.Single(staffComments);
            Assert.True(note.IsInternal);
            Assert.Equal("Customer may have a bad cable.", note.Body);

            using var customerClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(customerClient, customerEmail);
            var customerComments = await customerClient.GetFromJsonAsync<List<TicketCommentDto>>(
                $"/api/v1/tickets/{ticket}/comments");
            Assert.NotNull(customerComments);
            Assert.Empty(customerComments);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Customers_cannot_add_internal_notes()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);

        try
        {
            var ticket = await CreateTicketAsync(factory, customerEmail);
            using var customerClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(customerClient, customerEmail);

            var response = await customerClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments",
                new { body = "Please hide this.", isInternal = true });

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            var comments = await customerClient.GetFromJsonAsync<List<TicketCommentDto>>(
                $"/api/v1/tickets/{ticket}/comments");
            Assert.NotNull(comments);
            Assert.Empty(comments);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
        }
    }

    [Fact]
    public async Task An_internal_note_does_not_satisfy_the_public_reply_rule()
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
            await agentClient.PostAsync($"/api/v1/tickets/{ticket}/claim", null);
            await agentClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/status",
                new { status = ResolveDesk.Domain.Tickets.TicketStatus.InProgress });
            await agentClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments", new { body = "Internal diagnosis.", isInternal = true });

            var resolve = await agentClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/status",
                new { status = ResolveDesk.Domain.Tickets.TicketStatus.Resolved });

            Assert.Equal(HttpStatusCode.Conflict, resolve.StatusCode);
            var stored = await TestTickets.FindAsync(factory, ticket);
            Assert.NotNull(stored);
            Assert.Null(stored.FirstRespondedAt);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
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
