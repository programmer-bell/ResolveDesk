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
        group.MapGet("/{id:guid}", GetById);
        group.MapPost("", Create).RequireAuthorization(AdminPolicy);
        group.MapPut("/{id:guid}", Update).RequireAuthorization(AdminPolicy);

        return endpoints;
    }

    private static async Task<IResult> ListActive(
        ICategoryQueries queries,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await queries.ListActiveAsync(cancellationToken));

    private static async Task<IResult> GetById(
        Guid id,
        ICategoryQueries queries,
        CancellationToken cancellationToken)
    {
        var category = await queries.GetActiveByIdAsync(id, cancellationToken);
        return category is null ? ApiErrors.NotFound() : TypedResults.Ok(category);
    }

    private static async Task<IResult> Create(
        CreateCategoryRequest request,
        ICategoryManagement categoryManagement,
        CancellationToken cancellationToken)
    {
        var result = await categoryManagement.CreateAsync(request, cancellationToken);
        if (!result.Succeeded)
        {
            return ApiErrors.From(result)!;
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
            : ApiErrors.From(result)!;
    }

    private static void AdminPolicy(Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder policy)
    {
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
        policy.RequireRole(RoleNames.Admin);
    }

    public sealed record CategoryResponse(Guid Id, string Name, bool IsActive);
}
