using System.Security.Claims;

namespace ResolveDesk.Web;

public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// Reads the user id from a cookie principal or a JWT. The JWT handler may map "sub"
    /// to NameIdentifier, but checking both keeps this working if claim mapping changes.
    /// </summary>
    public static Guid? GetUserId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("sub");

        return Guid.TryParse(value, out var userId) ? userId : null;
    }
}
