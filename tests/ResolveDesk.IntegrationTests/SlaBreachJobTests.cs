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

public class SlaBreachJobTests
{
    private static readonly DateTimeOffset Start =
        DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds());

    [Fact]
    public async Task Breaches_are_flagged_once_and_paused_or_closed_tickets_are_skipped()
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
            var responseOnly = await InsertTicketAsync(factory, customerId, categoryId, ticket =>
            {
                ticket.FirstResponseDueAt = Start.AddHours(-1);
                ticket.ResolutionDueAt = Start.AddDays(2);
            });
            var resolutionOnly = await InsertTicketAsync(factory, customerId, categoryId, ticket =>
            {
                ticket.Status = TicketStatus.InProgress;
                ticket.AssigneeId = agentId;
                ticket.FirstRespondedAt = Start.AddHours(-2);
                ticket.FirstResponseDueAt = Start.AddDays(2);
                ticket.ResolutionDueAt = Start.AddHours(-1);
            });
            var both = await InsertTicketAsync(factory, customerId, categoryId, ticket =>
            {
                ticket.FirstResponseDueAt = Start.AddHours(-2);
                ticket.ResolutionDueAt = Start.AddHours(-2);
            });
            var notDue = await InsertTicketAsync(factory, customerId, categoryId, ticket =>
            {
                ticket.FirstResponseDueAt = Start.AddHours(1);
                ticket.ResolutionDueAt = Start.AddDays(1);
            });
            var paused = await InsertTicketAsync(factory, customerId, categoryId, ticket =>
            {
                ticket.PausedAt = Start.AddHours(-3);
                ticket.FirstResponseDueAt = Start.AddHours(-1);
                ticket.ResolutionDueAt = Start.AddHours(-1);
            });
            var closed = await InsertTicketAsync(factory, customerId, categoryId, ticket =>
            {
                ticket.Status = TicketStatus.Closed;
                ticket.FirstResponseDueAt = Start.AddHours(-1);
                ticket.ResolutionDueAt = Start.AddHours(-1);
            });
            var alreadyFlagged = await InsertTicketAsync(factory, customerId, categoryId, ticket =>
            {
                ticket.ResponseBreachedAt = Start.AddDays(-1);
                ticket.FirstResponseDueAt = Start.AddHours(-1);
                ticket.ResolutionDueAt = Start.AddDays(1);
            });

            await using var scope = factory.Services.CreateAsyncScope();
            var jobs = scope.ServiceProvider.GetRequiredService<ISlaJobs>();
            // The database is shared with other tests, so assert on these tickets only.
            await jobs.FlagBreachesAsync(CancellationToken.None);

            var responseTicket = await TestTickets.FindAsync(factory, responseOnly);
            Assert.NotNull(responseTicket);
            Assert.NotNull(responseTicket.ResponseBreachedAt);
            Assert.Null(responseTicket.ResolutionBreachedAt);

            var resolutionTicket = await TestTickets.FindAsync(factory, resolutionOnly);
            Assert.NotNull(resolutionTicket);
            Assert.Null(resolutionTicket.ResponseBreachedAt);
            Assert.NotNull(resolutionTicket.ResolutionBreachedAt);

            var bothTicket = await TestTickets.FindAsync(factory, both);
            Assert.NotNull(bothTicket);
            Assert.NotNull(bothTicket.ResponseBreachedAt);
            Assert.NotNull(bothTicket.ResolutionBreachedAt);

            foreach (var untouched in new[] { notDue, paused, closed })
            {
                var ticket = await TestTickets.FindAsync(factory, untouched);
                Assert.NotNull(ticket);
                Assert.Null(ticket.ResponseBreachedAt);
                Assert.Null(ticket.ResolutionBreachedAt);
            }

            var flaggedBefore = await TestTickets.FindAsync(factory, alreadyFlagged);
            Assert.NotNull(flaggedBefore);
            Assert.Equal(Start.AddDays(-1), flaggedBefore.ResponseBreachedAt);

            var ids = new[] { responseOnly, resolutionOnly, both, notDue, paused, closed, alreadyFlagged };
            var events = await ReadEventsAsync(factory, ids);
            Assert.Single(events, item =>
                item.TicketId == responseOnly && item.Type == TicketEventType.ResponseBreached);
            Assert.Single(events, item =>
                item.TicketId == resolutionOnly && item.Type == TicketEventType.ResolutionBreached);
            Assert.Single(events, item =>
                item.TicketId == both && item.Type == TicketEventType.ResponseBreached);
            Assert.Single(events, item =>
                item.TicketId == both && item.Type == TicketEventType.ResolutionBreached);
            Assert.All(events, item => Assert.Null(item.ActorId)); // written by the system

            var eventCount = events.Count;
            await jobs.FlagBreachesAsync(CancellationToken.None); // a repeat run changes nothing
            Assert.Equal(eventCount, (await ReadEventsAsync(factory, ids)).Count);
            var repeated = await TestTickets.FindAsync(factory, both);
            Assert.NotNull(repeated);
            Assert.Equal(bothTicket.ResponseBreachedAt, repeated.ResponseBreachedAt);
            Assert.Equal(bothTicket.ResolutionBreachedAt, repeated.ResolutionBreachedAt);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
            await TestIdentity.DeleteUserAsync(factory, agentEmail);
        }
    }

    [Fact]
    public async Task Paused_ticket_is_flagged_only_after_resuming_with_an_expired_deadline()
    {
        var clock = new TestClock(Start);
        using var factory = CreateFactory(clock);
        var customerEmail = TestIdentity.UniqueEmail();
        var customerId = await TestIdentity.CreateUserAndGetIdAsync(
            factory, customerEmail, roles: [RoleNames.Customer]);
        var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

        try
        {
            var ticketId = await InsertTicketAsync(factory, customerId, categoryId, ticket =>
            {
                ticket.PausedAt = Start.AddHours(-3);
                ticket.FirstRespondedAt = Start.AddHours(-4);
                ticket.ResolutionDueAt = Start.AddHours(-1);
            });

            await using var scope = factory.Services.CreateAsyncScope();
            var jobs = scope.ServiceProvider.GetRequiredService<ISlaJobs>();
            await jobs.FlagBreachesAsync(CancellationToken.None);

            var before = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(before);
            Assert.Null(before.ResolutionBreachedAt);

            // Resuming pushes the deadline forward by the three paused hours: now + 2 h.
            await TestTickets.UpdateAsync(factory, ticketId, ticket => ticket.Resume(Start));
            await jobs.FlagBreachesAsync(CancellationToken.None);

            var afterResume = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(afterResume);
            Assert.Null(afterResume.ResolutionBreachedAt);

            clock.Advance(TimeSpan.FromHours(3));
            await jobs.FlagBreachesAsync(CancellationToken.None);

            var ticketResult = await TestTickets.FindAsync(factory, ticketId);
            Assert.NotNull(ticketResult);
            Assert.Equal(Start.AddHours(3), ticketResult.ResolutionBreachedAt);
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory, customerId);
            await TestIdentity.DeleteUserAsync(factory, customerEmail);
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
        WebApplicationFactory<Program> factory, Guid[] ticketIds)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();
        return await context.TicketEvents
            .AsNoTracking()
            .Where(ticketEvent => ticketIds.Contains(ticketEvent.TicketId))
            .ToListAsync();
    }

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
