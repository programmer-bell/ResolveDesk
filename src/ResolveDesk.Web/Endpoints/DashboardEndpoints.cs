using Microsoft.AspNetCore.Authentication.JwtBearer;
using ResolveDesk.Application.Dashboard;
using ResolveDesk.Domain.Users;

namespace ResolveDesk.Web.Endpoints;

public static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapDashboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup("/api/v1/dashboard")
            .WithTags("Dashboard")
            .RequireAuthorization(policy =>
            {
                policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireRole(RoleNames.Agent, RoleNames.Admin);
            })
            .MapGet("/summary", Summary);

        return endpoints;
    }

    private static async Task<IResult> Summary(
        IDashboardQueries queries,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await queries.GetSummaryAsync(cancellationToken));
}
