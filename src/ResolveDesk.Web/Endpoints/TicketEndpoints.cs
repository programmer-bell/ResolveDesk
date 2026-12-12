using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.Web.Endpoints;

public static class TicketEndpoints
{
    public static IEndpointRouteBuilder MapTicketEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/tickets")
            .WithTags("Tickets")
            .RequireAuthorization(policy =>
            {
                policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
            });

        group.MapPost("", CreateTicket)
            .RequireAuthorization(policy =>
            {
                policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireRole(RoleNames.Customer);
            });

        group.MapGet("", ListTickets);
        group.MapGet("/{id:guid}", GetTicket);
        group.MapPost("/{id:guid}/claim", Claim).RequireAuthorization(policy =>
        {
            policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
            policy.RequireRole(RoleNames.Agent, RoleNames.Admin);
        });
        group.MapPut("/{id:guid}/assignee", Assign).RequireAuthorization(policy =>
        {
            policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
            policy.RequireRole(RoleNames.Admin);
        });
        group.MapGet("/{id:guid}/comments", GetComments);
        group.MapPost("/{id:guid}/comments", AddPublicComment);
        group.MapPost("/{id:guid}/status", ChangeStatus);
        group.MapPut("/{id:guid}/priority", ChangePriority).RequireAuthorization(policy =>
        {
            policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
            policy.RequireRole(RoleNames.Agent, RoleNames.Admin);
        });
        group.MapGet("/{id:guid}/events", GetEvents).RequireAuthorization(policy =>
        {
            policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
            policy.RequireRole(RoleNames.Agent, RoleNames.Admin);
        });

        return endpoints;
    }

    private static async Task<IResult> ChangeStatus(
        Guid id,
        ChangeStatusRequest request,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await ticketService.ChangeStatusAsync(
            id, request.Status, CreateActor(user, userId), cancellationToken);
        return ActionFailure(result) ?? TypedResults.NoContent();
    }

    private static async Task<IResult> ChangePriority(
        Guid id,
        ChangePriorityRequest request,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await ticketService.ChangePriorityAsync(
            id, request.Priority, CreateActor(user, userId), cancellationToken);
        return ActionFailure(result) ?? TypedResults.NoContent();
    }

    private static async Task<IResult> GetEvents(
        Guid id,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var events = await ticketService.GetEventsAsync(
            id, new TicketViewer(userId, true), cancellationToken);
        return events is null ? TypedResults.NotFound() : TypedResults.Ok(events);
    }

    private static async Task<IResult> GetComments(
        Guid id,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var viewer = CreateViewer(user, userId);
        var comments = await ticketService.GetCommentsAsync(id, viewer, cancellationToken);
        return comments is null ? TypedResults.NotFound() : TypedResults.Ok(comments);
    }

    private static async Task<IResult> AddPublicComment(
        Guid id,
        AddCommentRequest request,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var actor = CreateActor(user, userId);
        var result = request.IsInternal
            ? await ticketService.AddInternalNoteAsync(id, actor, request.Body, cancellationToken)
            : await ticketService.AddPublicCommentAsync(id, actor, request.Body, cancellationToken);
        return ActionFailure(result) ?? TypedResults.NoContent();
    }

    private static async Task<IResult> Claim(
        Guid id,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await ticketService.ClaimTicketAsync(id, CreateActor(user, userId), cancellationToken);
        return ActionFailure(result) ?? TypedResults.NoContent();
    }

    private static async Task<IResult> Assign(
        Guid id,
        AssignTicketRequest request,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await ticketService.AssignTicketAsync(
            id, request.AssigneeId, CreateActor(user, userId), cancellationToken);
        return ActionFailure(result) ?? TypedResults.NoContent();
    }

    private static IResult? ActionFailure(TicketActionResult result) =>
        result.Status switch
        {
            TicketActionStatus.Success => null,
            TicketActionStatus.NotFound => TypedResults.NotFound(),
            TicketActionStatus.Forbidden => TypedResults.Forbid(),
            TicketActionStatus.ValidationFailed => TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["ticket"] = result.Errors.ToArray() }),
            TicketActionStatus.InvalidTransition or TicketActionStatus.Conflict =>
                TypedResults.Conflict(new { errors = result.Errors }),
            _ => TypedResults.Problem()
        };

    private static TicketActor CreateActor(ClaimsPrincipal user, Guid userId) =>
        new(userId, user.IsInRole(RoleNames.Agent), user.IsInRole(RoleNames.Admin));

    private static async Task<IResult> ListTickets(
        string? search,
        TicketStatus? status,
        Priority? priority,
        Guid? category,
        Guid? assignee,
        int? page,
        int? pageSize,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await ticketService.ListTicketsAsync(
            CreateViewer(user, userId),
            new TicketQuery(
                search,
                status,
                priority,
                category,
                assignee,
                page ?? 1,
                pageSize ?? TicketQuery.DefaultPageSize),
            cancellationToken);

        return TypedResults.Ok(result);
    }

    private static async Task<IResult> GetTicket(
        Guid id,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var ticket = await ticketService.GetTicketAsync(id, CreateViewer(user, userId), cancellationToken);
        return ticket is null ? TypedResults.NotFound() : TypedResults.Ok(ticket);
    }

    private static TicketViewer CreateViewer(ClaimsPrincipal user, Guid userId) =>
        new(userId, user.IsInRole(RoleNames.Agent) || user.IsInRole(RoleNames.Admin));

    private static async Task<IResult> CreateTicket(
        CreateTicketRequest request,
        ClaimsPrincipal user,
        ITicketService ticketService,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } customerId)
        {
            return TypedResults.Unauthorized();
        }

        var result = await ticketService.CreateTicketAsync(customerId, request, cancellationToken);
        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["ticket"] = result.Errors.ToArray()
            });
        }

        return TypedResults.Created(
            $"/api/v1/tickets/{result.TicketId}",
            new TicketCreatedResponse(
                result.TicketId!.Value,
                result.Number!.Value,
                request.Title!.Trim(),
                TicketStatus.New,
                Priority.Normal));
    }

    public sealed record TicketCreatedResponse(
        Guid Id,
        long Number,
        string Title,
        TicketStatus Status,
        Priority Priority);

    public sealed record AssignTicketRequest(Guid AssigneeId);

    public sealed record ChangeStatusRequest(TicketStatus Status);

    public sealed record ChangePriorityRequest(Priority Priority);

    public sealed record AddCommentRequest(string? Body, bool IsInternal = false);
}
