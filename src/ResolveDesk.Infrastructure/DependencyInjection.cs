using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.StackExchangeRedis;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ResolveDesk.Application.Categories;
using ResolveDesk.Application.Dashboard;
using ResolveDesk.Application.Sla;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Application.Users;
using ResolveDesk.Infrastructure.Authentication;
using ResolveDesk.Infrastructure.Categories;
using ResolveDesk.Infrastructure.Dashboard;
using ResolveDesk.Infrastructure.Identity;
using ResolveDesk.Infrastructure.Persistence;
using ResolveDesk.Infrastructure.Sla;
using ResolveDesk.Infrastructure.Tickets;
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

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<ResolveDeskDbContext>()
            .AddSignInManager();

        // API bearer tokens. The UI keeps using Identity cookies (registered by the web project).
        var jwt = new JwtOptions
        {
            Issuer = configuration["Jwt:Issuer"]
                ?? throw new InvalidOperationException("Jwt:Issuer is missing."),
            Audience = configuration["Jwt:Audience"]
                ?? throw new InvalidOperationException("Jwt:Audience is missing."),
            SigningKey = configuration["Jwt:SigningKey"]
                ?? throw new InvalidOperationException("Jwt:SigningKey is missing. Set JWT_SIGNING_KEY."),
            ExpiryMinutes = configuration.GetValue("Jwt:ExpiryMinutes", 60)
        };
        if (Encoding.UTF8.GetByteCount(jwt.SigningKey) < 32)
        {
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes (256 bits) for HS256.");
        }

        services.AddSingleton(jwt);
        services.AddSingleton<JwtTokenService>();
        services.AddAuthentication()
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ClockSkew = TimeSpan.FromSeconds(30),
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true
                };
                options.Events = new JwtBearerEvents
                {
                    // A JWT is stateless, so re-check the account on every request. This makes
                    // deactivation (and role changes) effective immediately instead of at expiry.
                    OnTokenValidated = async context =>
                    {
                        var userIdValue = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub)
                            ?? context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                        if (!Guid.TryParse(userIdValue, out var userId))
                        {
                            context.Fail("The token has no valid user identifier.");
                            return;
                        }

                        var contextFactory = context.HttpContext.RequestServices
                            .GetRequiredService<IDbContextFactory<ResolveDeskDbContext>>();
                        await using var database = await contextFactory.CreateDbContextAsync(context.HttpContext.RequestAborted);
                        var user = await database.Users
                            .AsNoTracking()
                            .SingleOrDefaultAsync(candidate => candidate.Id == userId, context.HttpContext.RequestAborted);
                        if (user is null || !user.IsActive)
                        {
                            context.Fail("The user is inactive or no longer exists.");
                            return;
                        }

                        var roles = await (
                                from userRole in database.UserRoles
                                join role in database.Roles on userRole.RoleId equals role.Id
                                where userRole.UserId == userId && role.Name != null
                                select role.Name)
                            .ToListAsync(context.HttpContext.RequestAborted);

                        var identity = context.Principal?.Identities.FirstOrDefault();
                        if (identity is null)
                        {
                            context.Fail("The token has no identity.");
                            return;
                        }

                        var claims = identity.Claims
                            .Where(claim => claim.Type != ClaimTypes.Role && claim.Type != "role")
                            .ToList();
                        claims.AddRange(roles.Select(role => new System.Security.Claims.Claim(ClaimTypes.Role, role)));
                        claims.AddRange(roles.Select(role => new System.Security.Claims.Claim("role", role)));
                        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                            claims,
                            identity.AuthenticationType,
                            identity.NameClaimType,
                            identity.RoleClaimType));
                    }
                };
            });

        // Read-heavy dashboard summaries: short-lived, shared through Redis as the secondary
        // cache. The dashboard still works if Redis is down (the query falls back to Postgres).
        services.AddStackExchangeRedisCache(options =>
        {
            options.Configuration = redisConnection;
            options.InstanceName = "resolvedesk:";
        });
        services.AddHybridCache(options =>
        {
            options.DefaultEntryOptions = new HybridCacheEntryOptions
            {
                Expiration = CachedDashboardQueries.CacheDuration,
                LocalCacheExpiration = CachedDashboardQueries.CacheDuration
            };
        });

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
        services.AddScoped<IUserRegistration, UserRegistration>();
        services.AddScoped<IAgentManagement, AgentManagement>();
        services.AddScoped<ICategoryQueries, CategoryQueries>();
        services.AddScoped<ICategoryManagement, CategoryManagement>();
        services.AddScoped<ITicketService, TicketService>();
        services.AddScoped<ISlaJobs, SlaJobs>();
        services.AddScoped<DashboardQueries>();
        services.AddScoped<IDashboardQueries, CachedDashboardQueries>();

        return services;
    }
}
