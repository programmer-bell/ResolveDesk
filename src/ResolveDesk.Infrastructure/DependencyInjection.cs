using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.StackExchangeRedis;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ResolveDesk.Infrastructure.Identity;
using ResolveDesk.Infrastructure.Persistence;
using StackExchange.Redis;

namespace ResolveDesk.Infrastructure;

public static class DependencyInjection
{
    public const string DataProtectionKeyName = "resolvedesk:dataprotection-keys";

    /// <summary>
    /// Registers Infrastructure services. The web project calls this at startup.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var databaseConnection = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is missing. Set ConnectionStrings__Default.");
        var redisConnection = configuration.GetConnectionString("Redis")
            ?? throw new InvalidOperationException("Connection string 'Redis' is missing. Set ConnectionStrings__Redis.");

        // A factory (not a scoped context) because Blazor Server components live longer
        // than one request: each operation creates and disposes its own context.
        services.AddDbContextFactory<ResolveDeskDbContext>(options => options.UseNpgsql(databaseConnection));

        services.AddIdentityCore<ApplicationUser>(options => options.User.RequireUniqueEmail = true)
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<ResolveDeskDbContext>()
            .AddSignInManager();

        // Cookie encryption keys live in Redis so they survive container restarts.
        // Registered lazily: nothing connects to Redis until a key is actually used.
        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));
        services.AddDataProtection()
            .SetApplicationName("ResolveDesk");
        services.AddOptions<KeyManagementOptions>()
            .Configure<IConnectionMultiplexer>((options, redis) =>
                options.XmlRepository = new RedisXmlRepository(() => redis.GetDatabase(), DataProtectionKeyName));

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<DatabaseSeeder>();

        return services;
    }
}
