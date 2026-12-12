using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Identity;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

public class DemoSeedTests
{
    private static readonly string[] DemoEmails =
    [
        "alice.customer@example.com",
        "bob.customer@example.com",
        "agent@example.com",
        "agent2@example.com"
    ];

    private static readonly string[] DemoTicketTitles =
    [
        "Office printer refuses to print",
        "VPN disconnects every few minutes",
        "Laptop freezes during video calls",
        "Replacement monitor has a cracked corner",
        "New starter cannot access shared mailbox",
        "Email sync fails on the office phone"
    ];

    [Fact]
    public async Task Demo_data_is_seeded_once_in_development()
    {
        using var factory = CreateFactory("Development");
        await CleanupAsync(factory);

        try
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();

            await seeder.SeedAsync(CancellationToken.None);
            await seeder.SeedAsync(CancellationToken.None); // running twice changes nothing

            await using var checkScope = factory.Services.CreateAsyncScope();
            var userManager = checkScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var alice = await userManager.FindByEmailAsync(DemoEmails[0]);
            var bob = await userManager.FindByEmailAsync(DemoEmails[1]);
            var agent = await userManager.FindByEmailAsync(DemoEmails[2]);
            var secondAgent = await userManager.FindByEmailAsync(DemoEmails[3]);

            Assert.NotNull(alice);
            Assert.NotNull(bob);
            Assert.NotNull(agent);
            Assert.NotNull(secondAgent);
            Assert.True(await userManager.IsInRoleAsync(alice, RoleNames.Customer));
            Assert.True(await userManager.IsInRoleAsync(bob, RoleNames.Customer));
            Assert.True(await userManager.IsInRoleAsync(agent, RoleNames.Agent));
            Assert.True(await userManager.IsInRoleAsync(secondAgent, RoleNames.Agent));

            var contextFactory = checkScope.ServiceProvider
                .GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
            await using var context = await contextFactory.CreateDbContextAsync();
            var customerIds = new[] { alice.Id, bob.Id };
            var tickets = await context.Tickets
                .AsNoTracking()
                .Where(ticket => customerIds.Contains(ticket.CustomerId)
                    && DemoTicketTitles.Contains(ticket.Title))
                .ToListAsync();

            Assert.Equal(DemoTicketTitles.Length, tickets.Count);
            Assert.Contains(tickets, ticket => ticket.Title == "Office printer refuses to print"
                && ticket.Status == TicketStatus.New && ticket.AssigneeId == null);
            Assert.Contains(tickets, ticket => ticket.Title == "Replacement monitor has a cracked corner"
                && ticket.Status == TicketStatus.WaitingOnCustomer && ticket.PausedAt != null);
            Assert.Contains(tickets, ticket => ticket.Title == "Email sync fails on the office phone"
                && ticket.ResponseBreachedAt != null && ticket.ResolutionBreachedAt != null);

            var laptop = Assert.Single(tickets, ticket => ticket.Title == "Laptop freezes during video calls");
            Assert.Equal(2, await context.TicketComments.CountAsync(comment => comment.TicketId == laptop.Id));
        }
        finally
        {
            await CleanupAsync(factory);
        }
    }

    [Fact]
    public async Task Demo_data_is_never_seeded_in_production()
    {
        using var factory = CreateFactory("Production");
        await CleanupAsync(factory);

        try
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
            await seeder.SeedAsync(CancellationToken.None);

            await using var checkScope = factory.Services.CreateAsyncScope();
            var userManager = checkScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            foreach (var email in DemoEmails)
            {
                Assert.Null(await userManager.FindByEmailAsync(email));
            }
        }
        finally
        {
            await CleanupAsync(factory);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(string environment) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Demo:Seed"] = "true" }));
        });

    private static async Task CleanupAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var customerEmail in DemoEmails.Take(2))
        {
            var customer = await userManager.FindByEmailAsync(customerEmail);
            if (customer is not null)
            {
                await TestTickets.DeleteForCustomerAsync(factory, customer.Id);
            }
        }

        foreach (var email in DemoEmails)
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }
}
