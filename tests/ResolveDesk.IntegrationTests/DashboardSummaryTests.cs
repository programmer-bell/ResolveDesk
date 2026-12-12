using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Application.Dashboard;
using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

public class DashboardSummaryTests
{
    private const string SummaryPath = "/api/v1/dashboard/summary";
    private const string PagePath = "/dashboard";

    [Fact]
    public async Task Summary_counts_open_breached_unassigned_and_active_agents()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var inactiveEmail = TestIdentity.UniqueEmail();
        var adminEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);
        var inactiveId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, inactiveEmail, isActive: false, roles: [RoleNames.Agent]);
        await TestIdentity.CreateUserAsync(factory, adminEmail, roles: [RoleNames.Admin]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);
        var now = DateTimeOffset.UtcNow;

        try
        {
            await TestDashboard.ClearCacheAsync(factory);
            using var client = factory.CreateClient();
            await TestApi.AuthenticateAsync(client, agentEmail);
            // Other test classes share this database, so compare against a snapshot.
            var before = await client.GetFromJsonAsync<DashboardSummary>(SummaryPath);
            Assert.NotNull(before);

            await InsertTicketAsync(factory, customerId, categoryId, now, _ => { }); // New, unassigned
            await InsertTicketAsync(factory, customerId, categoryId, now, ticket =>
            {
                ticket.Status = TicketStatus.Assigned;
                ticket.AssigneeId = agentId;
            });
            await InsertTicketAsync(factory, customerId, categoryId, now, ticket =>
            {
                ticket.Status = TicketStatus.WaitingOnCustomer;
                ticket.AssigneeId = agentId;
                ticket.PausedAt = now.AddMinutes(-30);
                ticket.ResponseBreachedAt = now.AddMinutes(-10);
            });
            await InsertTicketAsync(factory, customerId, categoryId, now, ticket =>
            {
                ticket.Status = TicketStatus.InProgress;
                ticket.AssigneeId = inactiveId; // inactive agents have no queue row
                ticket.ResolutionBreachedAt = now.AddMinutes(-5);
            });
            await InsertTicketAsync(factory, customerId, categoryId, now, ticket =>
            {
                ticket.Status = TicketStatus.Resolved;
                ticket.AssigneeId = agentId;
                ticket.ResolvedAt = now.AddMinutes(-20);
                ticket.ResolutionBreachedAt = now.AddMinutes(-10);
            });
            await InsertTicketAsync(factory, customerId, categoryId, now, ticket =>
            {
                ticket.Status = TicketStatus.Closed;
                ticket.AssigneeId = agentId;
                ticket.ClosedAt = now.AddMinutes(-10);
                ticket.ResponseBreachedAt = now.AddMinutes(-30);
            });

            await TestDashboard.ClearCacheAsync(factory); // read the new rows, not the baseline snapshot
            var summary = await client.GetFromJsonAsync<DashboardSummary>(SummaryPath);
            Assert.NotNull(summary);
            Assert.Equal(4, summary.Open - before.Open); // New + Assigned + Waiting + InProgress
            Assert.Equal(3, summary.Breached - before.Breached); // Waiting, inactive's, Resolved
            Assert.Equal(1, summary.Unassigned - before.Unassigned);

            var agentQueue = Assert.Single(summary.PerAgent, candidate => candidate.AgentId == agentId);
            var previousQueue = before.PerAgent.SingleOrDefault(candidate => candidate.AgentId == agentId);
            Assert.Equal(2, agentQueue.Open - (previousQueue?.Open ?? 0));
            Assert.Equal(2, agentQueue.Breached - (previousQueue?.Breached ?? 0));
            Assert.DoesNotContain(summary.PerAgent, candidate => candidate.AgentId == inactiveId);
            Assert.InRange(summary.GeneratedAt, now.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
            await TestIdentity.DeleteUserAsync(factory, inactiveEmail);
            await TestIdentity.DeleteUserAsync(factory, adminEmail);
        }
    }

    [Fact]
    public async Task Customers_and_anonymous_callers_cannot_read_the_summary()
    {
        using var factory = new WebApplicationFactory<Program>();
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, customerEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            using var anonymous = factory.CreateClient();
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(SummaryPath)).StatusCode);

            using var customer = factory.CreateClient();
            await TestApi.AuthenticateAsync(customer, customerEmail);
            Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync(SummaryPath)).StatusCode);

            using var agent = factory.CreateClient();
            await TestApi.AuthenticateAsync(agent, agentEmail);
            Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync(SummaryPath)).StatusCode);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Dashboard_page_is_only_available_to_staff()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var anonymous = TestBrowser.CreateClient(factory);
        var anonymousResponse = await anonymous.GetAsync(PagePath);
        Assert.Equal(HttpStatusCode.Redirect, anonymousResponse.StatusCode);
        Assert.StartsWith("/login", anonymousResponse.Headers.Location!.AbsolutePath);

        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, customerEmail, roles: [RoleNames.Customer]);
        await TestIdentity.CreateUserAsync(factory, agentEmail, roles: [RoleNames.Agent]);

        try
        {
            using var customer = TestBrowser.CreateClient(factory);
            await LoginAsync(customer, customerEmail);
            var denied = await customer.GetAsync(PagePath);
            Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode);
            Assert.StartsWith("/access-denied", denied.Headers.Location!.AbsolutePath);

            using var agent = TestBrowser.CreateClient(factory);
            await LoginAsync(agent, agentEmail);
            var page = await agent.GetStringAsync(PagePath);
            Assert.Contains("Dashboard", page);
            Assert.Contains("Unassigned", page);
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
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

    private static async Task<Guid> InsertTicketAsync(
        WebApplicationFactory<Program> factory,
        Guid customerId,
        Guid categoryId,
        DateTimeOffset createdAt,
        Action<Ticket> adjust)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        var policy = await context.SlaPolicies.SingleAsync(candidate => candidate.Priority == Priority.Normal);
        var ticket = Ticket.Create(
            "Printer is broken",
            "The office printer refuses to print anything.",
            categoryId,
            customerId,
            createdAt,
            policy);
        adjust(ticket);

        context.Tickets.Add(ticket);
        await context.SaveChangesAsync();
        return ticket.Id;
    }
}
