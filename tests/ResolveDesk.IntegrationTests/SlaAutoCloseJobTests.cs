using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Application.Sla;
using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

public class SlaAutoCloseJobTests
{
    private static readonly DateTimeOffset Start =
        DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds());

    [Fact]
    public async Task Resolved_ticket_is_closed_after_72_hours_and_only_once()
    {
        var clock = new TestClock(Start);
        using var factory = CreateFactory(clock);
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            var ticketId = await InsertResolvedTicketAsync(
                factory, customerId, categoryId, agentId, Start.AddHours(-73));

            await using var scope = factory.Services.CreateAsyncScope();
            var jobs = scope.ServiceProvider.GetRequiredService<ISlaJobs>();
            await jobs.AutoCloseResolvedAsync(CancellationToken.None);

            var closed = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(closed);
            Assert.Equal(TicketStatus.Closed, closed.Status);
            Assert.Equal(Start, closed.ClosedAt);
            Assert.Equal(Start.AddHours(-73), closed.ResolvedAt); // reopen history stays intact

            var events = await ReadEventsAsync(factory, ticketId);
            var closeEvent = Assert.Single(events, item =>
                item.Type == TicketEventType.StatusChanged
                && item.OldValue == nameof(TicketStatus.Resolved)
                && item.NewValue == nameof(TicketStatus.Closed));
            Assert.Null(closeEvent.ActorId); // the system did it
            Assert.Equal(Start, closeEvent.CreatedAt);

            await jobs.AutoCloseResolvedAsync(CancellationToken.None); // a repeat run is a no-op

            var repeated = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(repeated);
            Assert.Equal(Start, repeated.ClosedAt);
            Assert.Equal(events.Count, (await ReadEventsAsync(factory, ticketId)).Count);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Tickets_outside_the_auto_close_rule_are_left_alone()
    {
        var clock = new TestClock(Start);
        using var factory = CreateFactory(clock);
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            var fresh = await InsertResolvedTicketAsync(
                factory, customerId, categoryId, agentId, Start.AddHours(-71));
            var old = await InsertResolvedTicketAsync(
                factory, customerId, categoryId, agentId, Start.AddHours(-100));
            var noResolvedAt = await InsertTicketAsync(factory, customerId, categoryId, ticket =>
            {
                ticket.Status = TicketStatus.Resolved;
                ticket.AssigneeId = agentId;
            });

            await using var scope = factory.Services.CreateAsyncScope();
            var jobs = scope.ServiceProvider.GetRequiredService<ISlaJobs>();
            await jobs.AutoCloseResolvedAsync(CancellationToken.None);

            var freshTicket = await TestTickets.FindAsync(factory, fresh);
            Assert.NotNull(freshTicket);
            Assert.Equal(TicketStatus.Resolved, freshTicket.Status);
            Assert.Null(freshTicket.ClosedAt);

            var oldTicket = await TestTickets.FindAsync(factory, old);
            Assert.NotNull(oldTicket);
            Assert.Equal(TicketStatus.Closed, oldTicket.Status);

            var missingTimestamp = await TestTickets.FindAsync(factory, noResolvedAt);
            Assert.NotNull(missingTimestamp);
            Assert.Equal(TicketStatus.Resolved, missingTimestamp.Status);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Customer_can_reopen_within_the_window_before_the_job_acts()
    {
        var clock = new TestClock(Start);
        using var factory = CreateFactory(clock);
        var customerEmail = TestIdentity.UniqueEmail();
        var agentEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var agentId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, agentEmail, roles: [RoleNames.Agent]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            var ticketId = await InsertResolvedTicketAsync(
                factory, customerId, categoryId, agentId, Start.AddHours(-71));

            using var client = factory.CreateClient();
            await TestApi.AuthenticateAsync(client, customerEmail);
            var reopen = await client.PostAsJsonAsync(
                $"/api/v1/tickets/{ticketId}/status", new { status = TicketStatus.InProgress });
            Assert.Equal(HttpStatusCode.NoContent, reopen.StatusCode);

            await using var scope = factory.Services.CreateAsyncScope();
            var jobs = scope.ServiceProvider.GetRequiredService<ISlaJobs>();
            await jobs.AutoCloseResolvedAsync(CancellationToken.None);

            var ticket = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(ticket);
            Assert.Equal(TicketStatus.InProgress, ticket.Status);
            Assert.Null(ticket.ClosedAt);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(TestClock clock) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Sla:JobIntervalSeconds"] = "3600" }));
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock));
        });

    private static async Task<List<TicketEvent>> ReadEventsAsync(
        WebApplicationFactory<Program> factory, Guid ticketId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();
        return await context.TicketEvents
            .AsNoTracking()
            .Where(ticketEvent => ticketEvent.TicketId == ticketId)
            .ToListAsync();
    }

    private static Task<Guid> InsertResolvedTicketAsync(
        WebApplicationFactory<Program> factory,
        Guid customerId,
        Guid categoryId,
        Guid agentId,
        DateTimeOffset resolvedAt) =>
        InsertTicketAsync(factory, customerId, categoryId, ticket =>
        {
            ticket.Status = TicketStatus.Resolved;
            ticket.AssigneeId = agentId;
            ticket.FirstRespondedAt = resolvedAt.AddHours(-1);
            ticket.ResolvedAt = resolvedAt;
            ticket.PausedAt = resolvedAt;
        });

    private static async Task<Guid> InsertTicketAsync(
        WebApplicationFactory<Program> factory,
        Guid customerId,
        Guid categoryId,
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
            Start,
            policy);
        adjust(ticket);

        context.Tickets.Add(ticket);
        await context.SaveChangesAsync();
        return ticket.Id;
    }
}
