using System.ComponentModel.DataAnnotations;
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
            return TypedResults.ValidationProblem(errors);
        }

        var result = await agentManagement.CreateAgentAsync(request, cancellationToken);
        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["agent"] = result.Errors.ToArray()
            });
        }

        return TypedResults.Created(
            $"/api/v1/users/{result.UserId}",
            new AgentResponse(result.UserId!.Value, request.Email, request.DisplayName, IsActive: true));
    }

    private static async Task<IResult> UpdateAgent(
        Guid id,
        UpdateAgentRequest request,
        IAgentManagement agentManagement,
        CancellationToken cancellationToken)
    {
        var result = await agentManagement.UpdateAgentAsync(id, request, cancellationToken);

        return result.Status switch
        {
            AgentResultStatus.NotFound => TypedResults.NotFound(),
            AgentResultStatus.ValidationFailed => TypedResults.ValidationProblem(
                new Dictionary<string, string[]> { ["agent"] = result.Errors.ToArray() }),
            _ => TypedResults.NoContent()
        };
    }

    public sealed record AgentResponse(Guid Id, string Email, string DisplayName, bool IsActive);
}
