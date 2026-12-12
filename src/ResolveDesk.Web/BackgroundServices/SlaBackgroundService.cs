using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ResolveDesk.Application.Sla;

namespace ResolveDesk.Web.BackgroundServices;

/// <summary>
/// Runs SLA maintenance on a tick. Each run is safe to repeat, so two app instances
/// cannot flag the same breach twice. The interval is configurable so tests can stop it.
/// </summary>
public sealed class SlaBackgroundService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IConfiguration configuration,
    ILogger<SlaBackgroundService> logger) : BackgroundService
{
    private readonly TimeSpan _interval =
        TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("Sla:JobIntervalSeconds", 60)));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval, timeProvider);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            using var scope = scopeFactory.CreateScope();
            var jobs = scope.ServiceProvider.GetRequiredService<ISlaJobs>();

            try
            {
                await jobs.FlagBreachesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // A failed job must not stop the other one or kill the service.
                logger.LogError(exception, "The SLA breach job failed. It will retry on the next tick.");
            }

            try
            {
                await jobs.AutoCloseResolvedAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The SLA auto-close job failed. It will retry on the next tick.");
            }
        }
    }
}
