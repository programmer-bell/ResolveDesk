using Microsoft.AspNetCore.Authentication.JwtBearer;
using ResolveDesk.Application.Categories;
using ResolveDesk.Domain.Users;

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
        group.MapPost("", Create).RequireAuthorization(AdminPolicy);
        group.MapPut("/{id:guid}", Update).RequireAuthorization(AdminPolicy);

        return endpoints;
    }

    private static async Task<IResult> ListActive(
        ICategoryQueries queries,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await queries.ListActiveAsync(cancellationToken));

    private static async Task<IResult> Create(
        CreateCategoryRequest request,
        ICategoryManagement categoryManagement,
        CancellationToken cancellationToken)
    {
        var result = await categoryManagement.CreateAsync(request, cancellationToken);
        if (!result.Succeeded)
        {
            return Failure(result);
        }

        return TypedResults.Created(
            $"/api/v1/categories/{result.CategoryId}",
            new CategoryResponse(result.CategoryId!.Value, request.Name!.Trim(), IsActive: true));
    }

    private static async Task<IResult> Update(
        Guid id,
        UpdateCategoryRequest request,
        ICategoryManagement categoryManagement,
        CancellationToken cancellationToken)
    {
        var result = await categoryManagement.UpdateAsync(id, request, cancellationToken);
        return result.Succeeded
            ? TypedResults.NoContent()
            : Failure(result);
    }

    private static IResult Failure(CategoryResult result) =>
        result.Status switch
        {
            CategoryResultStatus.NotFound => TypedResults.NotFound(),
            _ => TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["category"] = result.Errors.ToArray()
            })
        };

    private static void AdminPolicy(Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder policy)
    {
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
        policy.RequireRole(RoleNames.Admin);
    }

    public sealed record CategoryResponse(Guid Id, string Name, bool IsActive);
}
