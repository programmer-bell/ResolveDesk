using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ResolveDesk.IntegrationTests;

/// <summary>
/// Acts like a browser for tests: keeps cookies and posts forms with their antiforgery token.
/// </summary>
internal static class TestBrowser
{
    public static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string path, Dictionary<string, string> fields)
    {
        var page = await client.GetStringAsync(path);
        fields["__RequestVerificationToken"] = ExtractAntiforgeryToken(page);

        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(path, content);
    }

    public static string ExtractAntiforgeryToken(string html)
    {
        var input = Regex.Match(html, "<input[^>]*__RequestVerificationToken[^>]*>").Value;
        var token = Regex.Match(input, "value=\"([^\"]+)\"").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(token), "No antiforgery token found in the page.");
        return token;
    }
}
