using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Infrastructure.Identity;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.IntegrationTests;

internal static class TestTickets
{
    public static async Task<Guid> FirstActiveCategoryIdAsync(WebApplicationFactory<Program> factory)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        return await context.Categories
            .Where(category => category.IsActive)
            .Select(category => category.Id)
            .FirstAsync();
    }

    public static async Task<Guid> CategoryIdByNameAsync(
        WebApplicationFactory<Program> factory,
        string name)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        return await context.Categories
            .Where(category => category.Name == name)
            .Select(category => category.Id)
            .SingleAsync();
    }

    public static async Task UpdateAsync(
        WebApplicationFactory<Program> factory,
        Guid ticketId,
        Action<ResolveDesk.Domain.Tickets.Ticket> update)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        var ticket = await context.Tickets.SingleAsync(candidate => candidate.Id == ticketId);
        update(ticket);
        await context.SaveChangesAsync();
    }

    public static async Task<Guid> GetUserIdAsync(WebApplicationFactory<Program> factory, string email)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        return user.Id;
    }

    public static async Task DeleteForCustomerAsync(
        WebApplicationFactory<Program> factory,
        Guid customerId)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        var ticketIds = await context.Tickets
            .Where(ticket => ticket.CustomerId == customerId)
            .Select(ticket => ticket.Id)
            .ToListAsync();
        var comments = await context.TicketComments
            .Where(comment => ticketIds.Contains(comment.TicketId))
            .ToListAsync();
        context.TicketComments.RemoveRange(comments);

        var events = await context.TicketEvents
            .Where(ticketEvent => ticketIds.Contains(ticketEvent.TicketId))
            .ToListAsync();
        context.TicketEvents.RemoveRange(events);

        var tickets = await context.Tickets
            .Where(ticket => ticket.CustomerId == customerId)
            .ToListAsync();
        context.Tickets.RemoveRange(tickets);
        await context.SaveChangesAsync();
    }

    public static async Task<ResolveDesk.Domain.Tickets.Ticket?> FindAsync(
        WebApplicationFactory<Program> factory,
        Guid ticketId)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        return await context.Tickets.AsNoTracking().SingleOrDefaultAsync(ticket => ticket.Id == ticketId);
    }

    public static async Task<ResolveDesk.Domain.Tickets.Ticket?> FindByCustomerAsync(
        WebApplicationFactory<Program> factory,
        Guid customerId)
    {
        await TestDatabase.EnsureMigratedAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
        await using var context = await contextFactory.CreateDbContextAsync();

        return await context.Tickets
            .AsNoTracking()
            .OrderByDescending(ticket => ticket.CreatedAt)
            .FirstOrDefaultAsync(ticket => ticket.CustomerId == customerId);
    }
}
