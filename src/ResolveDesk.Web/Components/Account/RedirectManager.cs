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
        // Only allow simple local paths. Reject protocol-relative and backslash forms
        // that some browsers normalise into absolute URLs.
        if (string.IsNullOrWhiteSpace(returnUrl)
            || !returnUrl.StartsWith("/", StringComparison.Ordinal)
            || returnUrl.StartsWith("//", StringComparison.Ordinal)
            || returnUrl.Contains('\\')
            || !Uri.IsWellFormedUriString(returnUrl, UriKind.Relative))
        {
            returnUrl = "/";
        }

        navigationManager.NavigateTo(returnUrl);
    }
}
