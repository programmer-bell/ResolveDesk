using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.IntegrationTests;

public class TicketUiActionTests
{
    [Fact]
    public async Task Agent_uses_the_details_page_actions_with_cookie_auth()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var otherAgentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);
        await TestIdentity.CreateUserAsync(factory, otherAgentEmail, roles: [RoleNames.Agent]);

        try
        {
            var ticketId = await CreateTicketAsync(factory, customerEmail);

            using var agentClient = TestBrowser.CreateClient(factory);
            await LoginAsync(agentClient, agentEmail);

            var details = await agentClient.GetStringAsync($"/tickets/{ticketId}");
            Assert.Contains("Claim ticket", details);

            var claim = await PostActionAsync(agentClient, ticketId, "claim", new Dictionary<string, string>());
            AssertRedirectsTo($"/tickets/{ticketId}", claim);

            var stored = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(stored);
            Assert.Equal(agentId, stored.AssigneeId);
            Assert.Equal(TicketStatus.Assigned, stored.Status);

            var start = await PostActionAsync(agentClient, ticketId, "status",
                new Dictionary<string, string> { ["status"] = nameof(TicketStatus.InProgress) });
            AssertRedirectsTo($"/tickets/{ticketId}", start);

            // Another agent can see the ticket but gets no working priority/status forms.
            using var otherClient = TestBrowser.CreateClient(factory);
            await LoginAsync(otherClient, otherAgentEmail);
            var otherDetails = await otherClient.GetStringAsync($"/tickets/{ticketId}");
            Assert.DoesNotContain("Change priority", otherDetails);
            var forbiddenPriority = await PostActionAsync(otherClient, ticketId, "priority",
                new Dictionary<string, string> { ["priority"] = nameof(Priority.Low) });
            Assert.Equal(HttpStatusCode.Redirect, forbiddenPriority.StatusCode);
            Assert.StartsWith($"/tickets/{ticketId}?error=", forbiddenPriority.Headers.Location!.OriginalString);

            var priority = await PostActionAsync(agentClient, ticketId, "priority",
                new Dictionary<string, string> { ["priority"] = nameof(Priority.Urgent) });
            AssertRedirectsTo($"/tickets/{ticketId}", priority);

            var commentPage = await agentClient.GetStringAsync($"/tickets/{ticketId}");
            var comment = await PostFormToDetailsAsync(agentClient, ticketId, commentPage,
                new Dictionary<string, string>
                {
                    ["_handler"] = "add-public-comment",
                    ["NewComment.Body"] = "We are investigating the printer now."
                });
            AssertRedirectsTo($"/tickets/{ticketId}", comment);

            var resolve = await PostActionAsync(agentClient, ticketId, "status",
                new Dictionary<string, string> { ["status"] = nameof(TicketStatus.Resolved) });
            AssertRedirectsTo($"/tickets/{ticketId}", resolve);

            stored = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(stored);
            Assert.Equal(Priority.Urgent, stored.Priority);
            Assert.Equal(TicketStatus.Resolved, stored.Status);
            Assert.NotNull(stored.ResolvedAt);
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
    public async Task Admin_assigns_from_details_and_customers_cannot_use_staff_actions()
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
            var ticketId = await CreateTicketAsync(factory, customerEmail);

            using var customerClient = TestBrowser.CreateClient(factory);
            await LoginAsync(customerClient, customerEmail);
            var customerDetails = await customerClient.GetStringAsync($"/tickets/{ticketId}");
            Assert.DoesNotContain("Claim ticket", customerDetails);

            var customerClaim = await PostActionAsync(customerClient, ticketId, "claim",
                new Dictionary<string, string>());
            Assert.Equal(HttpStatusCode.Redirect, customerClaim.StatusCode);
            Assert.StartsWith("/access-denied", customerClaim.Headers.Location!.AbsolutePath);

            var stored = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(stored);
            Assert.Equal(TicketStatus.New, stored.Status);
            Assert.Null(stored.AssigneeId);

            using var adminClient = TestBrowser.CreateClient(factory);
            await LoginAsync(adminClient, adminEmail);
            var assign = await PostActionAsync(adminClient, ticketId, "assign",
                new Dictionary<string, string> { ["assigneeId"] = agentId.ToString() });
            AssertRedirectsTo($"/tickets/{ticketId}", assign);

            stored = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(stored);
            Assert.Equal(agentId, stored.AssigneeId);
            Assert.Equal(TicketStatus.Assigned, stored.Status);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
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

    private static async Task<HttpResponseMessage> PostActionAsync(
        HttpClient client,
        Guid ticketId,
        string action,
        Dictionary<string, string> fields)
    {
        var page = await client.GetStringAsync($"/tickets/{ticketId}");
        fields["__RequestVerificationToken"] = TestBrowser.ExtractAntiforgeryToken(page);
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync($"/tickets/{ticketId}/{action}", content);
    }

    private static async Task<HttpResponseMessage> PostFormToDetailsAsync(
        HttpClient client,
        Guid ticketId,
        string page,
        Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = TestBrowser.ExtractAntiforgeryToken(page);
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync($"/tickets/{ticketId}", content);
    }

    private static void AssertRedirectsTo(string expectedPath, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location;
        Assert.NotNull(location);
        var actualPath = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        Assert.Equal(expectedPath, actualPath);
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
