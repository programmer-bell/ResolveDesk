using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ResolveDesk.Application.Categories;
using ResolveDesk.Application.Tickets;
using ResolveDesk.Application.Users;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure;
using ResolveDesk.Infrastructure.Identity;
using ResolveDesk.Infrastructure.Persistence;
using ResolveDesk.Web;
using ResolveDesk.Web.BackgroundServices;
using ResolveDesk.Web.Components;
using ResolveDesk.Web.Components.Account;
using ResolveDesk.Web.Endpoints;
using ResolveDesk.Web.HealthChecks;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
    .AddCheck<RedisHealthCheck>("redis", tags: ["ready"]);
builder.Services.AddInfrastructure(builder.Configuration);

// Trust X-Forwarded-* only from explicitly configured proxies/networks. The defaults
// remain loopback-only; production deployments should set ForwardedHeaders:KnownProxies
// or ForwardedHeaders:KnownNetworks for their reverse proxy.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;

    foreach (var proxy in builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
    {
        if (IPAddress.TryParse(proxy, out var address))
        {
            options.KnownProxies.Add(address);
        }
    }

    foreach (var network in builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
    {
        if (System.Net.IPNetwork.TryParse(network, out var parsed))
        {
            options.KnownIPNetworks.Add(parsed);
        }
    }
});
builder.Services.AddHostedService<SlaBackgroundService>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

// JWT challenges and forbids are also ProblemDetails, like every other API error.
builder.Services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
{
    options.Events ??= new JwtBearerEvents();
    options.Events.OnChallenge = async context =>
    {
        context.HandleResponse();
        context.Response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;
        await ApiErrors.Unauthorized().ExecuteAsync(context.HttpContext);
    };
    options.Events.OnForbidden = async context =>
        await ApiErrors.Forbidden().ExecuteAsync(context.HttpContext);
});

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddOpenApi();
}

// Cookie authentication for the UI. The API will use bearer tokens (docs/ARCHITECTURE.md).
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddIdentityCookies();
builder.Services.AddAuthorization();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/login";
    options.AccessDeniedPath = "/access-denied";
});
// Revalidate the security stamp sooner than the 30-minute default so deactivation
// takes effect promptly for UI sessions too.
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
    options.ValidationInterval = TimeSpan.FromMinutes(5));
builder.Services.AddScoped<RedirectManager>();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy(AuthEndpoints.RateLimitPolicy, context =>
    {
        // Read at request time so tests can lower the limit without restarting.
        var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
        var permitLimit = configuration.GetValue("RateLimiting:AuthPermitLimit", 10);
        var window = TimeSpan.FromSeconds(configuration.GetValue("RateLimiting:AuthWindowSeconds", 60));

        // One bucket per client IP. Behind a reverse proxy, forwarded headers must be trusted first.
        var partitionKey = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = window,
            QueueLimit = 0
        });
    });

    options.OnRejected = async (context, cancellationToken) =>
    {
        var configuration = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var windowSeconds = configuration.GetValue("RateLimiting:AuthWindowSeconds", 60);
        context.HttpContext.Response.Headers.RetryAfter = windowSeconds.ToString();
        await ApiErrors.TooManyRequests().ExecuteAsync(context.HttpContext);
    };
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
else
{
    app.UseWhen(
        context => !context.Request.Path.StartsWithSegments("/api"),
        branch => branch.UseDeveloperExceptionPage());
}

// API exceptions become ProblemDetails; UI exceptions keep their friendly pages.
app.UseExceptionHandler();
// The UI wants a friendly not-found page. API endpoints return ProblemDetails bodies,
// which status-code pages leave alone; the /api fallback below handles unmatched routes.
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseForwardedHeaders();
app.UseHttpsRedirection();
app.UseAntiforgery();
app.UseRateLimiter();

// Liveness answers "is the process up". It must never run dependency checks,
// otherwise a database outage would get the whole app restarted.
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});

// Readiness answers "can this instance serve traffic". It runs the database and
// Redis checks tagged "ready"; liveness above deliberately runs none.
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapCategoryEndpoints();
app.MapTicketEndpoints();
app.MapDashboardEndpoints();

// Unmatched API routes/methods get the same ProblemDetails body as known-endpoint errors
// instead of ASP.NET Core's empty 404/405 response.
app.MapFallback("/api/{**path:nonfile}", () => ApiErrors.NotFound("The API endpoint was not found."));

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(options => options.WithTitle("ResolveDesk API"));
}

// POST only: a GET logout would let any link or image log the user out.
app.MapPost("/logout", [RequireAntiforgeryToken] async (SignInManager<ApplicationUser> signInManager) =>
{
    await signInManager.SignOutAsync();
    return TypedResults.LocalRedirect("/");
});

// Used by the admin page's per-row buttons; the page itself is cookie-authenticated.
app.MapPost("/admin/agents/{id:guid}/toggle", [RequireAntiforgeryToken] async (
        Guid id, ClaimsPrincipal user, IAgentManagement agentManagement, CancellationToken cancellationToken) =>
    {
        var result = await agentManagement.ToggleActiveAsync(id, user.GetUserId()!.Value, cancellationToken);
        return result.Status == AgentResultStatus.NotFound
            ? Results.NotFound()
            : Results.LocalRedirect("/admin/agents");
    })
    .RequireAuthorization(policy => policy.RequireRole(RoleNames.Admin));

app.MapPost("/tickets/{id:guid}/status", [RequireAntiforgeryToken] async (
        Guid id, [FromForm] TicketStatus status, ClaimsPrincipal user, ITicketService ticketService,
        CancellationToken cancellationToken) =>
    {
        var actor = CreateTicketActor(user);
        if (actor is null)
        {
            return Results.Unauthorized();
        }

        var result = await ticketService.ChangeStatusAsync(id, status, actor, cancellationToken);
        return result.Succeeded
            ? Results.LocalRedirect($"/tickets/{id}")
            : Results.LocalRedirect(ErrorUrl(id, result));
    })
    .RequireAuthorization();

// Cookie-authenticated priority change from the ticket detail page.
app.MapPost("/tickets/{id:guid}/priority", [RequireAntiforgeryToken] async (
        Guid id, [FromForm] Priority priority, ClaimsPrincipal user, ITicketService ticketService,
        CancellationToken cancellationToken) =>
    {
        var actor = CreateTicketActor(user);
        if (actor is null)
        {
            return Results.Unauthorized();
        }

        var result = await ticketService.ChangePriorityAsync(id, priority, actor, cancellationToken);
        return result.Succeeded
            ? Results.LocalRedirect($"/tickets/{id}")
            : Results.LocalRedirect(ErrorUrl(id, result));
    })
    .RequireAuthorization(policy => policy.RequireRole(RoleNames.Agent, RoleNames.Admin));

// Used by the admin categories page; the page itself is cookie-authenticated.
app.MapPost("/admin/categories/{id:guid}/toggle", [RequireAntiforgeryToken] async (
        Guid id, ICategoryManagement categoryManagement, CancellationToken cancellationToken) =>
    {
        var result = await categoryManagement.ToggleActiveAsync(id, cancellationToken);
        return result.Status == CategoryResultStatus.NotFound
            ? Results.NotFound()
            : Results.LocalRedirect("/admin/categories");
    })
    .RequireAuthorization(policy => policy.RequireRole(RoleNames.Admin));

// Cookie-authenticated actions used by the ticket detail page.
app.MapPost("/tickets/{id:guid}/claim", [RequireAntiforgeryToken] async (
        Guid id, ClaimsPrincipal user, ITicketService ticketService, CancellationToken cancellationToken) =>
    {
        var actor = CreateTicketActor(user);
        if (actor is null)
        {
            return Results.Unauthorized();
        }

        var result = await ticketService.ClaimTicketAsync(id, actor, cancellationToken);
        return result.Succeeded
            ? Results.LocalRedirect($"/tickets/{id}")
            : Results.LocalRedirect(ErrorUrl(id, result));
    })
    .RequireAuthorization(policy => policy.RequireRole(RoleNames.Agent, RoleNames.Admin));

app.MapPost("/tickets/{id:guid}/assign", [RequireAntiforgeryToken] async (
        Guid id, [FromForm] Guid assigneeId, ClaimsPrincipal user, ITicketService ticketService,
        CancellationToken cancellationToken) =>
    {
        var actor = CreateTicketActor(user);
        if (actor is null)
        {
            return Results.Unauthorized();
        }

        var result = await ticketService.AssignTicketAsync(id, assigneeId, actor, cancellationToken);
        return result.Succeeded
            ? Results.LocalRedirect($"/tickets/{id}")
            : Results.LocalRedirect(ErrorUrl(id, result));
    })
    .RequireAuthorization(policy => policy.RequireRole(RoleNames.Admin));

// Migrate and seed on startup. Tests and tools turn this off with Database__SeedOnStartup=false.
if (app.Configuration.GetValue("Database:SeedOnStartup", true))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync(CancellationToken.None);
}

app.Run();

static ResolveDesk.Domain.Tickets.TicketActor? CreateTicketActor(ClaimsPrincipal user)
{
    if (user.GetUserId() is not { } userId)
    {
        return null;
    }

    return new ResolveDesk.Domain.Tickets.TicketActor(
        userId,
        user.IsInRole(RoleNames.Agent),
        user.IsInRole(RoleNames.Admin));
}

static string ErrorUrl(Guid ticketId, TicketActionResult result)
{
    var message = Uri.EscapeDataString(result.Errors.FirstOrDefault() ?? "The action failed.");
    return $"/tickets/{ticketId}?error={message}";
}

// Makes Program visible to WebApplicationFactory<Program> in the integration tests.
public partial class Program;
