using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ResolveDesk.Infrastructure.Persistence;

namespace ResolveDesk.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers Infrastructure services. The web project calls this at startup.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        // A factory (not a scoped context) because Blazor Server components live longer
        // than one request: each operation creates and disposes its own context.
        services.AddDbContextFactory<ResolveDeskDbContext>(options => options.UseNpgsql(connectionString));

        return services;
    }
}
