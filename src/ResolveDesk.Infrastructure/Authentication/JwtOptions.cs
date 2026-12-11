namespace ResolveDesk.Infrastructure.Authentication;

/// <summary>
/// Settings for issuing and validating API bearer tokens (JWT).
/// </summary>
public sealed class JwtOptions
{
    public required string Issuer { get; init; }

    public required string Audience { get; init; }

    public required string SigningKey { get; init; }

    public int ExpiryMinutes { get; init; } = 60;
}
