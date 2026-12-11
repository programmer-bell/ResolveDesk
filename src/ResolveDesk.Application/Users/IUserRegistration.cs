namespace ResolveDesk.Application.Users;

/// <summary>
/// Creates Customer accounts. Shared by the registration page and the API endpoint,
/// so the "self-registration is always a Customer" rule is written once.
/// </summary>
public interface IUserRegistration
{
    Task<RegistrationResult> RegisterCustomerAsync(RegistrationRequest request, CancellationToken cancellationToken);
}

public sealed record RegistrationRequest(string Email, string Password, string DisplayName);

public sealed record RegistrationResult(bool Succeeded, Guid? UserId, IReadOnlyList<string> Errors)
{
    public static RegistrationResult Success(Guid userId) => new(true, userId, []);

    public static RegistrationResult Failure(IReadOnlyList<string> errors) => new(false, null, errors);
}
