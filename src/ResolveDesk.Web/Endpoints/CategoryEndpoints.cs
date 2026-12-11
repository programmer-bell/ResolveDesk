using Microsoft.AspNetCore.Authentication.JwtBearer;
using ResolveDesk.Application.Categories;

namespace ResolveDesk.Web.Endpoints;

public static class CategoryEndpoints
{
    public static IEndpointRouteBuilder MapCategoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/categories")
            .WithTags("Categories")
            .RequireAuthorization(policy =>
            {
                policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
            });

        group.MapGet("", ListActive);

        return endpoints;
    }

    private static async Task<IResult> ListActive(
        ICategoryQueries queries,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await queries.ListActiveAsync(cancellationToken));
}
