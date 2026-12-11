using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ResolveDesk.IntegrationTests;

public class HealthEndpointTests
{
    private static WebApplicationFactory<Program> CreateFactory(Action<IServiceCollection>? configureServices = null)
        => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            if (configureServices is not null)
            {
                builder.ConfigureTestServices(configureServices);
            }
        });

    [Fact]
    public async Task Live_returns_ok()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ready_returns_ok_when_every_ready_check_passes()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ready_returns_service_unavailable_when_a_ready_check_fails()
    {
        using var factory = CreateFactory(services =>
            services.AddHealthChecks().AddCheck("failing", () => HealthCheckResult.Unhealthy(), tags: ["ready"]));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Live_stays_ok_when_a_ready_check_fails()
    {
        using var factory = CreateFactory(services =>
            services.AddHealthChecks().AddCheck("failing", () => HealthCheckResult.Unhealthy(), tags: ["ready"]));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ready_ignores_checks_without_the_ready_tag()
    {
        using var factory = CreateFactory(services =>
            services.AddHealthChecks().AddCheck("untagged", () => HealthCheckResult.Unhealthy()));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
