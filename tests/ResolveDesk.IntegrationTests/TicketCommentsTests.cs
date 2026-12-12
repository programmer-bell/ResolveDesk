using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class TicketCommentsTests
{
    [Fact]
    public async Task Public_comments_can_be_read_and_added_by_ticket_people()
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
            using var customerClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(customerClient, customerEmail);
            var first = await customerClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments", new { body = "Any update on this?" });
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

            using var agentClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(agentClient, agentEmail);
            var second = await agentClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments", new { body = "We are checking it." });
            Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);

            var comments = await customerClient.GetFromJsonAsync<List<TicketCommentDto>>(
                $"/api/v1/tickets/{ticket}/comments");
            Assert.NotNull(comments);
            Assert.Equal(2, comments.Count);
            Assert.Contains(comments, comment => comment.Body == "Any update on this?");
            Assert.Contains(comments, comment => comment.Body == "We are checking it.");

            var invalid = await customerClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments", new { body = "   " });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Closed_tickets_reject_public_comments_and_internal_notes()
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
            using var customerClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(customerClient, customerEmail);
            Assert.Equal(HttpStatusCode.NoContent,
                (await customerClient.PostAsJsonAsync($"/api/v1/tickets/{ticket}/status",
                    new { status = TicketStatus.Closed })).StatusCode);

            var publicComment = await customerClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments", new { body = "Can we reopen this?" });
            Assert.Equal(HttpStatusCode.Conflict, publicComment.StatusCode);

            using var agentClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(agentClient, agentEmail);
            var internalNote = await agentClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments", new { body = "Internal follow-up", isInternal = true });
            Assert.Equal(HttpStatusCode.Conflict, internalNote.StatusCode);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Customer_reply_resumes_a_waiting_ticket()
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
            await PostStatusAsync(agentClient, ticket, TicketStatus.InProgress);
            await agentClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments", new { body = "We need more information." });
            var waiting = await PostStatusAsync(agentClient, ticket, TicketStatus.WaitingOnCustomer);
            Assert.Equal(HttpStatusCode.NoContent, waiting.StatusCode);

            using var customerClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(customerClient, customerEmail);
            var reply = await customerClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments", new { body = "Here are the missing details." });
            Assert.Equal(HttpStatusCode.NoContent, reply.StatusCode);

            var stored = await TestTickets.FindAsync(factory, ticket);
            Assert.NotNull(stored);
            Assert.Equal(TicketStatus.InProgress, stored.Status);
            Assert.NotNull(stored.FirstRespondedAt);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Other_customers_cannot_read_or_add_comments()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var otherEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var otherId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, otherEmail, roles: [RoleNames.Customer]);

        try
        {
            var ticket = await CreateTicketAsync(factory, customerEmail);
            using var otherClient = factory.CreateClient();
            await TestApi.AuthenticateAsync(otherClient, otherEmail);

            var read = await otherClient.GetAsync($"/api/v1/tickets/{ticket}/comments");
            var write = await otherClient.PostAsJsonAsync(
                $"/api/v1/tickets/{ticket}/comments", new { body = "Can I see this?" });

            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, write.StatusCode);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestTickets.DeleteForCustomerAsync(factory, otherId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, otherEmail);
        }
    }

    private static Task<HttpResponseMessage> PostStatusAsync(
        HttpClient client, Guid ticketId, TicketStatus status) =>
        client.PostAsJsonAsync($"/api/v1/tickets/{ticketId}/status", new { status });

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
