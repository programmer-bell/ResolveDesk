using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using ResolveDesk.Application.Users;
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

        group.MapPost("/register", RegisterCustomer);
        group.MapPost("/token", IssueToken);

        return endpoints;
    }

    private static async Task<IResult> RegisterCustomer(
        RegisterRequest request,
        IUserRegistration registration,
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

        var result = await registration.RegisterCustomerAsync(
            new RegistrationRequest(request.Email, request.Password, request.DisplayName), cancellationToken);
        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["registration"] = result.Errors.ToArray()
            });
        }

        return TypedResults.Created(
            $"/api/v1/users/{result.UserId}",
            new RegisterResponse(result.UserId!.Value, request.Email, request.DisplayName));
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

    public sealed record RegisterRequest(string Email, string Password, string DisplayName);

    public sealed record RegisterResponse(Guid Id, string Email, string DisplayName);

    public sealed record TokenRequest(string Email, string Password);

    public sealed record TokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt);
}
