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

        return endpoints;
    }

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
}
