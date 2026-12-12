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
        context.TicketEvents.Add(NewEvent(ticket.Id, customerId, TicketEventType.Created, null, ticket.Title, ticket.CreatedAt));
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
            var pattern = $"%{EscapeLikePattern(request.Search.Trim())}%";
            tickets = tickets.Where(ticket =>
                EF.Functions.ILike(ticket.Title, pattern, "\\")
                || EF.Functions.ILike(ticket.Description, pattern, "\\"));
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
        var totalPages = totalCount == 0 ? 0 : (totalCount + pageSize - 1) / pageSize;
        if (page > Math.Max(1, totalPages))
        {
            return new TicketListResult([], page, pageSize, totalCount);
        }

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
        context.TicketEvents.Add(NewEvent(
            ticket.Id, actor.UserId, TicketEventType.Claimed, null, actor.UserId.ToString(), now));
        context.TicketEvents.Add(NewEvent(
            ticket.Id,
            actor.UserId,
            TicketEventType.StatusChanged,
            nameof(TicketStatus.New),
            nameof(TicketStatus.Assigned),
            now));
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

        var oldAssignee = ticket.AssigneeId?.ToString();
        var wasNew = ticket.Status == TicketStatus.New;
        if (wasNew)
        {
            ticket.Status = TicketStatus.Assigned;
        }

        ticket.AssigneeId = assigneeId;
        ticket.UpdatedAt = now;
        context.TicketEvents.Add(NewEvent(
            ticket.Id, actor.UserId, TicketEventType.Assigned, oldAssignee, assigneeId.ToString(), now));
        if (wasNew)
        {
            context.TicketEvents.Add(NewEvent(
                ticket.Id,
                actor.UserId,
                TicketEventType.StatusChanged,
                nameof(TicketStatus.New),
                nameof(TicketStatus.Assigned),
                now));
        }

        return await SaveAsync(context, cancellationToken);
    }

    public async Task<IReadOnlyList<TicketCommentDto>?> GetCommentsAsync(
        Guid ticketId,
        TicketViewer viewer,
        CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var ticket = await context.Tickets.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == ticketId, cancellationToken);
        if (ticket is null || (!viewer.CanSeeAllTickets && ticket.CustomerId != viewer.UserId))
        {
            return null;
        }

        var comments = context.TicketComments.AsNoTracking()
            .Where(comment => comment.TicketId == ticketId);
        if (!viewer.CanSeeAllTickets)
        {
            // Customers can never see internal notes.
            comments = comments.Where(comment => !comment.IsInternal);
        }

        return await (
                from comment in comments
                join author in context.Users.AsNoTracking() on comment.AuthorId equals author.Id
                orderby comment.CreatedAt
                select new TicketCommentDto(
                    comment.Id,
                    comment.AuthorId,
                    author.DisplayName,
                    comment.IsInternal,
                    comment.Body,
                    comment.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<TicketActionResult> AddPublicCommentAsync(
        Guid ticketId,
        TicketActor actor,
        string? body,
        CancellationToken cancellationToken)
    {
        var trimmedBody = body?.Trim() ?? string.Empty;
        if (trimmedBody.Length is < 1 or > 5000)
        {
            return TicketActionResult.Failure(
                TicketActionStatus.ValidationFailed,
                "A comment must be 1 to 5000 characters long.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var ticket = await context.Tickets.SingleOrDefaultAsync(
            candidate => candidate.Id == ticketId, cancellationToken);
        if (ticket is null)
        {
            return TicketActionResult.Failure(TicketActionStatus.NotFound, "The ticket was not found.");
        }

        var isCustomerReply = ticket.CustomerId == actor.UserId;
        if (!isCustomerReply && !actor.IsStaff)
        {
            return TicketActionResult.Failure(TicketActionStatus.NotFound, "The ticket was not found.");
        }

        if (ticket.Status == TicketStatus.Closed)
        {
            return TicketActionResult.Failure(
                TicketActionStatus.InvalidTransition,
                "Closed tickets cannot receive comments.");
        }

        var now = timeProvider.GetUtcNow();
        context.TicketComments.Add(new TicketComment
        {
            Id = Guid.CreateVersion7(),
            TicketId = ticket.Id,
            AuthorId = actor.UserId,
            Body = trimmedBody,
            IsInternal = false,
            CreatedAt = now
        });

        if (actor.IsStaff && ticket.FirstRespondedAt is null)
        {
            ticket.FirstRespondedAt = now;
        }

        if (isCustomerReply && ticket.Status == TicketStatus.WaitingOnCustomer)
        {
            var oldStatus = ticket.Status;
            ticket.Status = TicketStatus.InProgress;
            ticket.UpdatedAt = now;
            ticket.Resume(now);

            context.TicketEvents.Add(NewEvent(
                ticket.Id,
                actor.UserId,
                TicketEventType.StatusChanged,
                oldStatus.ToString(),
                nameof(TicketStatus.InProgress),
                now));
        }

        return await SaveAsync(context, cancellationToken);
    }

    public async Task<TicketActionResult> AddInternalNoteAsync(
        Guid ticketId,
        TicketActor actor,
        string? body,
        CancellationToken cancellationToken)
    {
        if (!actor.IsStaff)
        {
            return TicketActionResult.Failure(
                TicketActionStatus.Forbidden,
                "Only agents and admins can add internal notes.");
        }

        var trimmedBody = body?.Trim() ?? string.Empty;
        if (trimmedBody.Length is < 1 or > 5000)
        {
            return TicketActionResult.Failure(
                TicketActionStatus.ValidationFailed,
                "An internal note must be 1 to 5000 characters long.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var ticket = await context.Tickets.SingleOrDefaultAsync(
            candidate => candidate.Id == ticketId, cancellationToken);
        if (ticket is null)
        {
            return TicketActionResult.Failure(TicketActionStatus.NotFound, "The ticket was not found.");
        }

        if (ticket.Status == TicketStatus.Closed)
        {
            return TicketActionResult.Failure(
                TicketActionStatus.InvalidTransition,
                "Closed tickets cannot receive internal notes.");
        }

        context.TicketComments.Add(new TicketComment
        {
            Id = Guid.CreateVersion7(),
            TicketId = ticketId,
            AuthorId = actor.UserId,
            Body = trimmedBody,
            IsInternal = true,
            CreatedAt = timeProvider.GetUtcNow()
        });

        return await SaveAsync(context, cancellationToken);
    }

    public async Task ReleaseAssigneeAsync(
        Guid agentId,
        Guid? actorId,
        CancellationToken cancellationToken)
    {
        var activeStatuses = new[]
        {
            TicketStatus.Assigned, TicketStatus.InProgress, TicketStatus.WaitingOnCustomer
        };

        // A ticket can change while deactivation is in progress. Reload and retry a few
        // times rather than failing the whole deactivation on one stale row version.
        for (var attempt = 1; ; attempt++)
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var tickets = await context.Tickets
                .Where(ticket => ticket.AssigneeId == agentId && activeStatuses.Contains(ticket.Status))
                .ToListAsync(cancellationToken);
            if (tickets.Count == 0)
            {
                return;
            }

            var now = timeProvider.GetUtcNow();
            foreach (var ticket in tickets)
            {
                var oldStatus = ticket.Status;
                var oldAssignee = ticket.AssigneeId?.ToString();
                ticket.Status = TicketStatus.New;
                ticket.AssigneeId = null;
                ticket.UpdatedAt = now;
                ticket.Resume(now);

                context.TicketEvents.Add(NewEvent(
                    ticket.Id, actorId, TicketEventType.Assigned, oldAssignee, null, now));
                context.TicketEvents.Add(NewEvent(
                    ticket.Id,
                    actorId,
                    TicketEventType.StatusChanged,
                    oldStatus.ToString(),
                    nameof(TicketStatus.New),
                    now));
            }

            try
            {
                await context.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3)
            {
                // Retry with fresh row versions on the next loop.
            }
        }
    }

    public async Task<TicketActionResult> ChangeStatusAsync(
        Guid ticketId,
        TicketStatus targetStatus,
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

        if (!actor.IsStaff && !actor.IsSystem && ticket.CustomerId != actor.UserId)
        {
            // Another customer's ticket is indistinguishable from a missing one.
            return TicketActionResult.Failure(TicketActionStatus.NotFound, "The ticket was not found.");
        }

        var transition = (ticket.Status, targetStatus) switch
        {
            (TicketStatus.Assigned, TicketStatus.InProgress) => TicketTransition.StartWork,
            (TicketStatus.InProgress, TicketStatus.WaitingOnCustomer) => TicketTransition.WaitOnCustomer,
            (TicketStatus.WaitingOnCustomer, TicketStatus.InProgress) => TicketTransition.Resume,
            (TicketStatus.InProgress, TicketStatus.Resolved) => TicketTransition.Resolve,
            (TicketStatus.Resolved, TicketStatus.InProgress) => TicketTransition.Reopen,
            (TicketStatus.New, TicketStatus.Closed) => TicketTransition.Close,
            (TicketStatus.Resolved, TicketStatus.Closed) => TicketTransition.Close,
            _ => (TicketTransition?)null
        };

        var now = timeProvider.GetUtcNow();
        var hasPublicComment = transition == TicketTransition.Resolve
            && await HasPublicStaffCommentAsync(context, ticket.Id, cancellationToken);
        if (transition is null
            || !TicketWorkflow.IsAllowed(ticket, transition.Value, actor, now, hasPublicComment))
        {
            return TicketActionResult.Failure(
                TicketActionStatus.InvalidTransition,
                transition == TicketTransition.Resolve
                    && TicketWorkflow.CanActAsAssignee(ticket, actor)
                    ? "A public reply must exist before resolving."
                    : "That status change is not allowed.");
        }

        var oldStatus = ticket.Status;
        switch (transition.Value)
        {
            case TicketTransition.WaitOnCustomer:
                ticket.Pause(now);
                break;
            case TicketTransition.Resume:
                ticket.Resume(now);
                break;
            case TicketTransition.Resolve:
                ticket.ResolvedAt = now;
                ticket.Pause(now);
                break;
            case TicketTransition.Reopen:
                ticket.ResolvedAt = null;
                ticket.Resume(now);
                break;
            case TicketTransition.Close:
                ticket.ClosedAt = now;
                ticket.Pause(now);
                break;
        }

        ticket.Status = targetStatus;
        ticket.UpdatedAt = now;
        context.TicketEvents.Add(NewEvent(
            ticket.Id,
            actor.IsSystem ? null : actor.UserId,
            TicketEventType.StatusChanged,
            oldStatus.ToString(),
            targetStatus.ToString(),
            now));

        return await SaveAsync(context, cancellationToken);
    }

    public async Task<TicketActionResult> ChangePriorityAsync(
        Guid ticketId,
        Priority priority,
        TicketActor actor,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(priority))
        {
            return TicketActionResult.Failure(TicketActionStatus.ValidationFailed, "Choose a valid priority.");
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var ticket = await context.Tickets.SingleOrDefaultAsync(
            candidate => candidate.Id == ticketId, cancellationToken);
        if (ticket is null)
        {
            return TicketActionResult.Failure(TicketActionStatus.NotFound, "The ticket was not found.");
        }

        var now = timeProvider.GetUtcNow();
        if (!TicketWorkflow.CanChangePriority(ticket, actor))
        {
            return TicketActionResult.Failure(
                TicketActionStatus.Forbidden,
                "Only the assignee or an admin can change priority.");
        }

        var policy = await context.SlaPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Priority == priority, cancellationToken);
        if (policy is null)
        {
            return TicketActionResult.Failure(
                TicketActionStatus.ValidationFailed,
                "There is no SLA policy for that priority.");
        }

        var oldPriority = ticket.Priority;
        ticket.ChangePriority(priority, policy, now);
        ticket.UpdatedAt = now;
        context.TicketEvents.Add(NewEvent(
            ticket.Id,
            actor.UserId,
            TicketEventType.PriorityChanged,
            oldPriority.ToString(),
            priority.ToString(),
            now));

        return await SaveAsync(context, cancellationToken);
    }

    public async Task<IReadOnlyList<TicketEventDto>?> GetEventsAsync(
        Guid ticketId,
        TicketViewer viewer,
        CancellationToken cancellationToken)
    {
        if (!viewer.CanSeeAllTickets)
        {
            return null;
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        if (!await context.Tickets.AnyAsync(ticket => ticket.Id == ticketId, cancellationToken))
        {
            return null;
        }

        return await context.TicketEvents
            .AsNoTracking()
            .Where(ticketEvent => ticketEvent.TicketId == ticketId)
            .OrderBy(ticketEvent => ticketEvent.CreatedAt)
            .Select(ticketEvent => new TicketEventDto(
                ticketEvent.Id,
                ticketEvent.ActorId,
                ticketEvent.Type,
                ticketEvent.OldValue,
                ticketEvent.NewValue,
                ticketEvent.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    private static string EscapeLikePattern(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static async Task<bool> HasPublicStaffCommentAsync(
        ResolveDeskDbContext context,
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        var agent = RoleNames.Agent.ToUpperInvariant();
        var admin = RoleNames.Admin.ToUpperInvariant();

        return await (
                from comment in context.TicketComments
                join userRole in context.UserRoles on comment.AuthorId equals userRole.UserId
                join role in context.Roles on userRole.RoleId equals role.Id
                where comment.TicketId == ticketId
                    && !comment.IsInternal
                    && (role.NormalizedName == agent || role.NormalizedName == admin)
                select comment.Id)
            .AnyAsync(cancellationToken);
    }

    private static TicketEvent NewEvent(
        Guid ticketId,
        Guid? actorId,
        TicketEventType type,
        string? oldValue,
        string? newValue,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            TicketId = ticketId,
            ActorId = actorId,
            Type = type,
            OldValue = oldValue,
            NewValue = newValue,
            CreatedAt = now
        };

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
