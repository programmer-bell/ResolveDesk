using Microsoft.AspNetCore.Components;

namespace ResolveDesk.Web.Components.Account;

/// <summary>
/// Redirects after a form post in static server rendering, where a page sets a cookie
/// and must then send a real HTTP redirect instead of navigating in a circuit.
/// </summary>
public sealed class RedirectManager(NavigationManager navigationManager)
{
    public void RedirectTo(string? returnUrl)
    {
        // Only allow local paths: "//evil.example" and "/\evil.example" are absolute in browsers.
        if (string.IsNullOrWhiteSpace(returnUrl)
            || !Uri.IsWellFormedUriString(returnUrl, UriKind.Relative)
            || returnUrl.StartsWith("//", StringComparison.Ordinal)
            || returnUrl.StartsWith("/\\", StringComparison.Ordinal))
        {
            returnUrl = "/";
        }

        navigationManager.NavigateTo(returnUrl);
    }
}
