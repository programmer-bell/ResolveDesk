using Microsoft.AspNetCore.Identity;
using ResolveDesk.Infrastructure.Authentication;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.Web.Endpoints;

public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/auth")
            .WithTags("Auth")
            .RequireRateLimiting(RateLimitPolicy)
            .AllowAnonymous();

        group.MapPost("/token", IssueToken);

        return endpoints;
    }

    private static async Task<IResult> IssueToken(
        TokenRequest request,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        JwtTokenService tokenService,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("ResolveDesk.Web.Endpoints.AuthEndpoints");

        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["email"] = ["Email and password are required."]
            });
        }

        var user = await userManager.FindByEmailAsync(request.Email);
        if (user is null || !user.IsActive)
        {
            // Same answer for unknown, disabled and wrong-password accounts: do not enumerate users.
            return InvalidCredentials();
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            logger.LogWarning("Token request for locked-out account {Email}.", user.Email);
            return InvalidCredentials();
        }

        if (!result.Succeeded)
        {
            return InvalidCredentials();
        }

        var roles = await userManager.GetRolesAsync(user);
        var token = tokenService.CreateToken(user, roles);
        logger.LogInformation("Issued an API token for {Email}.", user.Email);

        return TypedResults.Ok(new TokenResponse(token.AccessToken, "Bearer", token.ExpiresAt));
    }

    private static IResult InvalidCredentials() =>
        TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid email or password.");

    public sealed record TokenRequest(string Email, string Password);

    public sealed record TokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt);
}
