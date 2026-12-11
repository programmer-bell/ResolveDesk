using Microsoft.EntityFrameworkCore;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.Infrastructure.Tickets;

public sealed class TicketService(
    IDbContextFactory<ResolveDeskDbContext> contextFactory,
    TimeProvider timeProvider)
    : ITicketService
{
    public async Task<CreateTicketResult> CreateTicketAsync(
        Guid customerId,
        CreateTicketRequest request,
        CancellationToken cancellationToken)
    {
        var title = request.Title?.Trim() ?? string.Empty;
        var description = request.Description?.Trim() ?? string.Empty;

        var errors = TicketRules.Validate(title, description);
        if (errors.Count > 0)
        {
            return CreateTicketResult.ValidationFailure(errors);
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var category = await context.Categories
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.Id == request.CategoryId && candidate.IsActive,
                cancellationToken);
        if (category is null)
        {
            return CreateTicketResult.ValidationFailure(["Choose an active category."]);
        }

        var policy = await context.SlaPolicies
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Priority == Priority.Normal, cancellationToken);

        var ticket = Ticket.Create(
            title,
            description,
            category.Id,
            customerId,
            timeProvider.GetUtcNow(),
            policy);

        context.Tickets.Add(ticket);
        await context.SaveChangesAsync(cancellationToken);

        return CreateTicketResult.Success(ticket.Id, ticket.Number);
    }
}
