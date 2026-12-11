using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace ResolveDesk.IntegrationTests;

internal static class TestApi
{
    public static async Task AuthenticateAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/token",
            new { email, password = TestIdentity.Password });
        response.EnsureSuccessStatusCode();

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
    }

    internal sealed record TokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt);
}
