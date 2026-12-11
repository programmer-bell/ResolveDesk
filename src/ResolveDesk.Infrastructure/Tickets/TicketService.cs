using Microsoft.EntityFrameworkCore;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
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

    public async Task<TicketListResult> ListTicketsAsync(
        TicketViewer viewer,
        TicketQuery request,
        CancellationToken cancellationToken)
    {
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = Math.Clamp(request.PageSize, 1, TicketQuery.MaxPageSize);

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var tickets = context.Tickets.AsNoTracking();
        if (!viewer.CanSeeAllTickets)
        {
            tickets = tickets.Where(ticket => ticket.CustomerId == viewer.UserId);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = $"%{request.Search.Trim()}%";
            tickets = tickets.Where(ticket =>
                EF.Functions.ILike(ticket.Title, pattern)
                || EF.Functions.ILike(ticket.Description, pattern));
        }

        if (request.Status is { } status)
        {
            tickets = tickets.Where(ticket => ticket.Status == status);
        }

        if (request.Priority is { } priority)
        {
            tickets = tickets.Where(ticket => ticket.Priority == priority);
        }

        if (request.CategoryId is { } categoryId)
        {
            tickets = tickets.Where(ticket => ticket.CategoryId == categoryId);
        }

        if (request.AssigneeId is { } assigneeId)
        {
            tickets = tickets.Where(ticket => ticket.AssigneeId == assigneeId);
        }

        var totalCount = await tickets.CountAsync(cancellationToken);

        var items = await (
                from ticket in tickets
                join category in context.Categories.AsNoTracking() on ticket.CategoryId equals category.Id
                join customer in context.Users.AsNoTracking() on ticket.CustomerId equals customer.Id
                join assignee in context.Users.AsNoTracking()
                    on ticket.AssigneeId equals (Guid?)assignee.Id into assignees
                from assignee in assignees.DefaultIfEmpty()
                orderby ticket.CreatedAt descending, ticket.Number descending
                select new TicketSummary(
                    ticket.Id,
                    ticket.Number,
                    ticket.Title,
                    ticket.Status,
                    ticket.Priority,
                    category.Name,
                    customer.DisplayName,
                    assignee == null ? null : assignee.DisplayName,
                    ticket.CreatedAt))
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new TicketListResult(items, page, pageSize, totalCount);
    }

    public async Task<TicketDetails?> GetTicketAsync(
        Guid ticketId,
        TicketViewer viewer,
        CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var ticket = context.Tickets.AsNoTracking().Where(candidate => candidate.Id == ticketId);
        if (!viewer.CanSeeAllTickets)
        {
            // A customer asking for someone else's ticket gets "not found", not "forbidden".
            ticket = ticket.Where(candidate => candidate.CustomerId == viewer.UserId);
        }

        return await (
                from candidate in ticket
                join category in context.Categories.AsNoTracking() on candidate.CategoryId equals category.Id
                join customer in context.Users.AsNoTracking() on candidate.CustomerId equals customer.Id
                join assignee in context.Users.AsNoTracking()
                    on candidate.AssigneeId equals (Guid?)assignee.Id into assignees
                from assignee in assignees.DefaultIfEmpty()
                select new TicketDetails(
                    candidate.Id,
                    candidate.Number,
                    candidate.Title,
                    candidate.Description,
                    candidate.Status,
                    candidate.Priority,
                    candidate.CategoryId,
                    category.Name,
                    candidate.CustomerId,
                    customer.DisplayName,
                    candidate.AssigneeId,
                    assignee == null ? null : assignee.DisplayName,
                    candidate.CreatedAt,
                    candidate.UpdatedAt,
                    candidate.FirstResponseDueAt,
                    candidate.ResolutionDueAt,
                    candidate.FirstRespondedAt,
                    candidate.ResolvedAt,
                    candidate.ClosedAt))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<TicketActionResult> ClaimTicketAsync(
        Guid ticketId,
        TicketActor actor,
        CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var ticket = await context.Tickets.SingleOrDefaultAsync(
            candidate => candidate.Id == ticketId, cancellationToken);
        if (ticket is null)
        {
            return TicketActionResult.Failure(TicketActionStatus.NotFound, "The ticket was not found.");
        }

        var now = timeProvider.GetUtcNow();
        if (!TicketWorkflow.IsAllowed(ticket, TicketTransition.Claim, actor, now))
        {
            return TicketActionResult.Failure(
                TicketActionStatus.InvalidTransition,
                "This ticket can no longer be claimed.");
        }

        ticket.AssigneeId = actor.UserId;
        ticket.Status = TicketStatus.Assigned;
        ticket.UpdatedAt = now;
        return await SaveAsync(context, cancellationToken);
    }

    public async Task<TicketActionResult> AssignTicketAsync(
        Guid ticketId,
        Guid assigneeId,
        TicketActor actor,
        CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var ticket = await context.Tickets.SingleOrDefaultAsync(
            candidate => candidate.Id == ticketId, cancellationToken);
        if (ticket is null)
        {
            return TicketActionResult.Failure(TicketActionStatus.NotFound, "The ticket was not found.");
        }

        var now = timeProvider.GetUtcNow();
        if (!TicketWorkflow.IsAllowed(ticket, TicketTransition.Assign, actor, now))
        {
            return TicketActionResult.Failure(
                TicketActionStatus.Forbidden,
                "Only an admin can assign an open ticket.");
        }

        var isActiveAgent = await (
                from userRole in context.UserRoles
                join role in context.Roles on userRole.RoleId equals role.Id
                join user in context.Users on userRole.UserId equals user.Id
                where userRole.UserId == assigneeId
                    && user.IsActive
                    && role.NormalizedName == RoleNames.Agent.ToUpperInvariant()
                select role.Id)
            .AnyAsync(cancellationToken);
        if (!isActiveAgent)
        {
            return TicketActionResult.Failure(
                TicketActionStatus.ValidationFailed,
                "Choose an active agent.");
        }

        if (ticket.Status == TicketStatus.New)
        {
            ticket.Status = TicketStatus.Assigned;
        }

        ticket.AssigneeId = assigneeId;
        ticket.UpdatedAt = now;
        return await SaveAsync(context, cancellationToken);
    }

    private static async Task<TicketActionResult> SaveAsync(
        ResolveDeskDbContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return TicketActionResult.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return TicketActionResult.Failure(
                TicketActionStatus.Conflict,
                "Someone else changed this ticket. Reload and try again.");
        }
    }
}
