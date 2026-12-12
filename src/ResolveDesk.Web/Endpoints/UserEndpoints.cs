using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using ResolveDesk.Application.Users;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.Web.Endpoints;

public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/users")
            .WithTags("Users")
            .RequireAuthorization(policy =>
            {
                // The API accepts bearer tokens only; UI cookies are for Razor pages.
                policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireRole(RoleNames.Admin);
            });

        group.MapPost("", CreateAgent);
        group.MapGet("/{id:guid}", GetAgent);
        group.MapPut("/{id:guid}", UpdateAgent);

        return endpoints;
    }

    private static async Task<IResult> CreateAgent(
        CreateAgentRequest request,
        IAgentManagement agentManagement,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Email) || !new EmailAddressAttribute().IsValid(request.Email))
        {
            errors["email"] = ["A valid email address is required."];
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            errors["password"] = ["A password is required."];
        }

        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            errors["displayName"] = ["A display name is required."];
        }

        if (errors.Count > 0)
        {
            return ApiErrors.Validation(errors);
        }

        var result = await agentManagement.CreateAgentAsync(request, cancellationToken);
        if (!result.Succeeded)
        {
            return ApiErrors.Validation(result.Errors, "agent");
        }

        return TypedResults.Created(
            $"/api/v1/users/{result.UserId}",
            new AgentResponse(result.UserId!.Value, request.Email, request.DisplayName, IsActive: true));
    }

    private static async Task<IResult> GetAgent(
        Guid id,
        IAgentManagement agentManagement,
        CancellationToken cancellationToken)
    {
        var agent = await agentManagement.GetAgentAsync(id, cancellationToken);
        return agent is null ? ApiErrors.NotFound() : TypedResults.Ok(agent);
    }

    private static async Task<IResult> UpdateAgent(
        Guid id,
        UpdateAgentRequest request,
        ClaimsPrincipal user,
        IAgentManagement agentManagement,
        CancellationToken cancellationToken)
    {
        if (user.GetUserId() is not { } actorId)
        {
            return ApiErrors.Unauthorized();
        }

        var result = await agentManagement.UpdateAgentAsync(id, actorId, request, cancellationToken);

        return ApiErrors.From(result) ?? TypedResults.NoContent();
    }

    public sealed record AgentResponse(Guid Id, string Email, string DisplayName, bool IsActive);
}
