using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.Infrastructure.Authentication;

/// <summary>
/// Creates the short-lived bearer tokens used by the API (the UI uses cookies).
/// </summary>
public sealed class JwtTokenService(JwtOptions options, TimeProvider timeProvider)
{
    private static readonly JsonWebTokenHandler Handler = new();

    public TokenResult CreateToken(ApplicationUser user, IEnumerable<string> roles)
    {
        var issuedAt = timeProvider.GetUtcNow();
        var expiresAt = issuedAt.AddMinutes(options.ExpiryMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(JwtRegisteredClaimNames.Name, user.DisplayName),
            new(JwtRegisteredClaimNames.Jti, Guid.CreateVersion7().ToString())
        };
        claims.AddRange(roles.Select(role => new Claim("role", role)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = options.Audience,
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.SigningKey)),
                SecurityAlgorithms.HmacSha256)
        };

        return new TokenResult(Handler.CreateToken(descriptor), expiresAt);
    }
}

public sealed record TokenResult(string AccessToken, DateTimeOffset ExpiresAt);
