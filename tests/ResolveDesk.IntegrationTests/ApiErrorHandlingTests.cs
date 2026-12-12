using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
using ResolveDesk.Web;

namespace ResolveDesk.IntegrationTests;

public class ApiErrorHandlingTests
{
    [Fact]
    public async Task Validation_failure_is_a_problem_details_response()
    {
        using var factory = new WebApplicationFactory<Program>();
        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email, roles: [RoleNames.Customer]);

        try
        {
            using var client = factory.CreateClient();
            await TestApi.AuthenticateAsync(client, email);
            var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);

            var response = await client.PostAsJsonAsync("/api/v1/tickets", new
            {
                categoryId,
                title = "bad",
                description = "too short"
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await ReadProblemAsync(response);
            Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
            Assert.True(problem.Extensions.ContainsKey("errors"));
        }
        finally
        {
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Auth_not_found_forbidden_and_conflict_all_use_problem_details()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var anonymous = factory.CreateClient();
        var unauthorized = await anonymous.GetAsync("/api/v1/tickets");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal("Bearer", unauthorized.Headers.WwwAuthenticate.ToString());
        Assert.Equal(StatusCodes.Status401Unauthorized, (await ReadProblemAsync(unauthorized)).Status);

        var email = TestIdentity.UniqueEmail();
        await TestIdentity.CreateUserAsync(factory, email, roles: [RoleNames.Customer]);

        try
        {
            using var client = factory.CreateClient();
            await TestApi.AuthenticateAsync(client, email);
            var categoryId = await TestTickets.FirstActiveCategoryIdAsync(factory);
            var created = await client.PostAsJsonAsync("/api/v1/tickets", new
            {
                categoryId,
                title = "Printer is broken",
                description = "The office printer refuses to print anything."
            });
            var ticket = await created.Content.ReadFromJsonAsync<TicketResponse>();
            Assert.NotNull(ticket);

            var forbidden = await client.GetAsync("/api/v1/dashboard/summary");
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal(StatusCodes.Status403Forbidden, (await ReadProblemAsync(forbidden)).Status);

            var notFound = await client.GetAsync($"/api/v1/tickets/{Guid.CreateVersion7()}");
            Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
            Assert.Equal(StatusCodes.Status404NotFound, (await ReadProblemAsync(notFound)).Status);

            Assert.Equal(HttpStatusCode.NoContent,
                (await client.PostAsJsonAsync($"/api/v1/tickets/{ticket.Id}/status",
                    new { status = TicketStatus.Closed })).StatusCode);
            var conflict = await client.PostAsJsonAsync($"/api/v1/tickets/{ticket.Id}/status",
                new { status = TicketStatus.InProgress });
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            var conflictProblem = await ReadProblemAsync(conflict);
            Assert.Equal(StatusCodes.Status409Conflict, conflictProblem.Status);
            Assert.True(conflictProblem.Extensions.ContainsKey("errors"));
        }
        finally
        {
            await TestTickets.DeleteForCustomerAsync(factory,
                await TestTickets.GetUserIdAsync(factory, email));
            await TestIdentity.DeleteUserAsync(factory, email);
        }
    }

    [Fact]
    public async Task Unknown_api_routes_also_return_problem_details()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, (await ReadProblemAsync(response)).Status);
    }

    [Fact]
    public async Task Unknown_ui_route_renders_the_not_found_page_with_a_404_status()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/no-such-page");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("Sorry, the content you are looking for does not exist.",
            await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Rate_limited_requests_are_problem_details_too()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["RateLimiting:AuthPermitLimit"] = "1",
                    ["RateLimiting:AuthWindowSeconds"] = "60"
                })));

        using var client = factory.CreateClient();
        var request = new { email = "missing@example.com", password = "wrong" };
        await client.PostAsJsonAsync("/api/v1/auth/token", request);

        var limited = await client.PostAsJsonAsync("/api/v1/auth/token", request);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("60", limited.Headers.RetryAfter?.Delta?.TotalSeconds.ToString());
        Assert.Equal(StatusCodes.Status429TooManyRequests, (await ReadProblemAsync(limited)).Status);
    }

    [Fact]
    public async Task Unhandled_api_errors_become_problem_details()
    {
        var handler = new ApiExceptionHandler(NullLogger<ApiExceptionHandler>.Instance);
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider()
        };
        context.Request.Path = "/api/v1/tickets";

        var handled = await handler.TryHandleAsync(context, new InvalidOperationException("boom"), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
    }

    [Fact]
    public async Task Development_serves_an_openapi_document_and_scalar_reference()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        var document = await client.GetStringAsync("/openapi/v1.json");
        Assert.Contains("/api/v1/tickets", document);
        Assert.Contains("openapi", document);

        var reference = await client.GetStringAsync("/scalar");
        Assert.Contains("scalar.aspnetcore.js", reference);
        Assert.Contains("ResolveDesk API", reference);
    }

    [Fact]
    public async Task Production_does_not_publish_the_api_reference()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/scalar")).StatusCode);
    }

    private static async Task<ProblemDetails> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        return problem;
    }

    private sealed record TicketResponse(Guid Id, long Number, string Title);
}
