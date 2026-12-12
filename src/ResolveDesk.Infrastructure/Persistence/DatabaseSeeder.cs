using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Domain.Users;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.Infrastructure.Persistence;

/// <summary>
/// Brings the database up to date and seeds data that must exist for the app to work.
/// Every step checks before it writes, so running it twice changes nothing.
/// </summary>
public sealed class DatabaseSeeder(
    IDbContextFactory<ResolveDeskDbContext> contextFactory,
    RoleManager<IdentityRole<Guid>> roleManager,
    UserManager<ApplicationUser> userManager,
    IConfiguration configuration,
    TimeProvider timeProvider,
    IWebHostEnvironment environment,
    ILogger<DatabaseSeeder> logger)
{
    private const string DemoPassword = "Demo123!";

    private static readonly string[] RoleNamesToSeed = [RoleNames.Customer, RoleNames.Agent, RoleNames.Admin];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await using (var context = await contextFactory.CreateDbContextAsync(cancellationToken))
        {
            await context.Database.MigrateAsync(cancellationToken);
        }

        await SeedRolesAsync();
        await SeedAdminAsync();
        await SeedDemoDataAsync(cancellationToken);
    }

    private async Task SeedRolesAsync()
    {
        foreach (var roleName in RoleNamesToSeed)
        {
            if (await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(new IdentityRole<Guid>(roleName) { Id = Guid.CreateVersion7() });
            if (!result.Succeeded)
            {
                throw new InvalidOperationException($"Could not create role '{roleName}': {Describe(result)}");
            }
        }
    }

    private async Task SeedAdminAsync()
    {
        var email = configuration["Admin:Email"];
        var password = configuration["Admin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "Admin user not seeded: set Admin:Email and Admin:Password (ADMIN_EMAIL and ADMIN_PASSWORD in .env).");
            return;
        }

        var admin = await userManager.FindByEmailAsync(email);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                Id = Guid.CreateVersion7(),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = configuration["Admin:DisplayName"] ?? "Administrator",
                IsActive = true,
                LockoutEnabled = true,
                CreatedAt = timeProvider.GetUtcNow()
            };

            var createResult = await userManager.CreateAsync(admin, password);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException($"Could not create the admin user: {Describe(createResult)}");
            }

            logger.LogInformation("Created the admin user {Email}.", email);
        }

        if (!await userManager.IsInRoleAsync(admin, RoleNames.Admin))
        {
            var roleResult = await userManager.AddToRoleAsync(admin, RoleNames.Admin);
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException($"Could not add {email} to the Admin role: {Describe(roleResult)}");
            }
        }
    }

    /// <summary>
    /// Small, recognisable data set for trying the app locally. It is opt-in (Demo:Seed)
    /// and double-guarded by the Development environment, so demo accounts can never be
    /// seeded into a production database by configuration alone.
    /// </summary>
    private async Task SeedDemoDataAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() || !configuration.GetValue("Demo:Seed", false))
        {
            return;
        }

        var now = DateTimeOffset.FromUnixTimeSeconds(timeProvider.GetUtcNow().ToUnixTimeSeconds());
        var alice = await EnsureDemoUserAsync(
            "alice.customer@example.com", "Alice Demo", RoleNames.Customer, now);
        var bob = await EnsureDemoUserAsync(
            "bob.customer@example.com", "Bob Demo", RoleNames.Customer, now);
        var agent = await EnsureDemoUserAsync(
            "agent@example.com", "Demo Agent", RoleNames.Agent, now);
        var secondAgent = await EnsureDemoUserAsync(
            "agent2@example.com", "Second Demo Agent", RoleNames.Agent, now);

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var categories = await context.Categories
            .AsNoTracking()
            .ToDictionaryAsync(category => category.Name, cancellationToken);
        var policies = await context.SlaPolicies
            .AsNoTracking()
            .ToDictionaryAsync(policy => policy.Priority, cancellationToken);

        var printer = await CreateDemoTicketAsync(
            context, alice.Id, categories["Hardware"].Id,
            "Office printer refuses to print",
            "The office printer on the second floor shows a paper jam error even though there is no jam.",
            now.AddHours(-2), Priority.Normal, policies, cancellationToken);
        if (printer is not null)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        var vpn = await CreateDemoTicketAsync(
            context, bob.Id, categories["Network"].Id,
            "VPN disconnects every few minutes",
            "The VPN connection drops after a few minutes and has to be reconnected several times a day.",
            now.AddDays(-1), Priority.High, policies, cancellationToken);
        if (vpn is not null)
        {
            vpn.Status = TicketStatus.Assigned;
            vpn.AssigneeId = agent.Id;
            vpn.UpdatedAt = now.AddHours(-20);
            AddDemoEvent(context, vpn.Id, agent.Id, TicketEventType.Claimed, null, agent.Id.ToString(), now.AddHours(-20));
            AddDemoEvent(context, vpn.Id, agent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.New), nameof(TicketStatus.Assigned), now.AddHours(-20));
            await context.SaveChangesAsync(cancellationToken);
        }

        var laptop = await CreateDemoTicketAsync(
            context, alice.Id, categories["Software"].Id,
            "Laptop freezes during video calls",
            "The laptop becomes unresponsive during video calls and sometimes has to be restarted.",
            now.AddDays(-2), Priority.Urgent, policies, cancellationToken);
        if (laptop is not null)
        {
            laptop.Status = TicketStatus.InProgress;
            laptop.AssigneeId = agent.Id;
            laptop.FirstRespondedAt = now.AddDays(-2).AddHours(1);
            laptop.UpdatedAt = now.AddHours(-3);
            AddDemoEvent(context, laptop.Id, agent.Id, TicketEventType.Claimed, null, agent.Id.ToString(), now.AddDays(-2).AddMinutes(30));
            AddDemoEvent(context, laptop.Id, agent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.New), nameof(TicketStatus.Assigned), now.AddDays(-2).AddMinutes(30));
            AddDemoEvent(context, laptop.Id, agent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.Assigned), nameof(TicketStatus.InProgress), now.AddDays(-2).AddHours(1));
            AddDemoComment(context, laptop, agent.Id, "I can reproduce the freeze. Please send the laptop logs after the next freeze.", false, now.AddDays(-2).AddHours(1));
            AddDemoComment(context, laptop, agent.Id, "Internal note: correlate the freeze with the last graphics driver update.", true, now.AddDays(-2).AddHours(2));
            await context.SaveChangesAsync(cancellationToken);
        }

        var monitor = await CreateDemoTicketAsync(
            context, bob.Id, categories["Hardware"].Id,
            "Replacement monitor has a cracked corner",
            "The replacement monitor arrived with a cracked corner and I need a replacement sent.",
            now.AddDays(-3), Priority.Normal, policies, cancellationToken);
        if (monitor is not null)
        {
            monitor.Status = TicketStatus.WaitingOnCustomer;
            monitor.AssigneeId = agent.Id;
            monitor.FirstRespondedAt = now.AddDays(-3).AddHours(2);
            monitor.Pause(now.AddHours(-5));
            monitor.UpdatedAt = now.AddHours(-5);
            AddDemoEvent(context, monitor.Id, agent.Id, TicketEventType.Claimed, null, agent.Id.ToString(), now.AddDays(-3).AddHours(1));
            AddDemoEvent(context, monitor.Id, agent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.New), nameof(TicketStatus.Assigned), now.AddDays(-3).AddHours(1));
            AddDemoEvent(context, monitor.Id, agent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.Assigned), nameof(TicketStatus.InProgress), now.AddDays(-3).AddHours(2));
            AddDemoEvent(context, monitor.Id, agent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.InProgress), nameof(TicketStatus.WaitingOnCustomer), now.AddHours(-5));
            AddDemoComment(context, monitor, agent.Id, "Could you send a photo of the cracked corner and the serial number?", false, now.AddHours(-5));
            await context.SaveChangesAsync(cancellationToken);
        }

        var mailbox = await CreateDemoTicketAsync(
            context, alice.Id, categories["Account"].Id,
            "New starter cannot access shared mailbox",
            "A new starter needs access to the shared support mailbox before their first shift.",
            now.AddDays(-4), Priority.Low, policies, cancellationToken);
        if (mailbox is not null)
        {
            mailbox.Status = TicketStatus.Resolved;
            mailbox.AssigneeId = agent.Id;
            mailbox.FirstRespondedAt = now.AddDays(-4).AddHours(2);
            mailbox.ResolvedAt = now.AddDays(-1);
            mailbox.PausedAt = now.AddDays(-1);
            mailbox.PausedSeconds = 3600;
            mailbox.RecalculateDeadlines(policies[Priority.Low]);
            mailbox.UpdatedAt = now.AddDays(-1);
            AddDemoEvent(context, mailbox.Id, agent.Id, TicketEventType.Claimed, null, agent.Id.ToString(), now.AddDays(-4).AddHours(1));
            AddDemoEvent(context, mailbox.Id, agent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.New), nameof(TicketStatus.Assigned), now.AddDays(-4).AddHours(1));
            AddDemoEvent(context, mailbox.Id, agent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.Assigned), nameof(TicketStatus.InProgress), now.AddDays(-4).AddHours(2));
            AddDemoEvent(context, mailbox.Id, agent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.InProgress), nameof(TicketStatus.Resolved), now.AddDays(-1));
            AddDemoComment(context, mailbox, agent.Id, "Access is granted. Please sign out and back in, then confirm the mailbox appears.", false, now.AddDays(-1).AddMinutes(-30));
            await context.SaveChangesAsync(cancellationToken);
        }

        var email = await CreateDemoTicketAsync(
            context, bob.Id, categories["Software"].Id,
            "Email sync fails on the office phone",
            "Email stopped syncing on the office phone yesterday and new messages do not arrive.",
            now.AddDays(-6), Priority.High, policies, cancellationToken);
        if (email is not null)
        {
            email.Status = TicketStatus.InProgress;
            email.AssigneeId = secondAgent.Id;
            email.ResponseBreachedAt = now.AddDays(-5);
            email.ResolutionBreachedAt = now.AddDays(-5);
            email.UpdatedAt = now.AddDays(-5);
            AddDemoEvent(context, email.Id, secondAgent.Id, TicketEventType.Claimed, null, secondAgent.Id.ToString(), now.AddDays(-6).AddHours(1));
            AddDemoEvent(context, email.Id, secondAgent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.New), nameof(TicketStatus.Assigned), now.AddDays(-6).AddHours(1));
            AddDemoEvent(context, email.Id, secondAgent.Id, TicketEventType.StatusChanged,
                nameof(TicketStatus.Assigned), nameof(TicketStatus.InProgress), now.AddDays(-6).AddHours(2));
            AddDemoEvent(context, email.Id, null, TicketEventType.ResponseBreached, null, null, now.AddDays(-5));
            AddDemoEvent(context, email.Id, null, TicketEventType.ResolutionBreached, null, null, now.AddDays(-5));
            await context.SaveChangesAsync(cancellationToken);
        }

        logger.LogInformation("Development demo data is present.");
    }

    private async Task<ApplicationUser> EnsureDemoUserAsync(
        string email,
        string displayName,
        string role,
        DateTimeOffset now)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                Id = Guid.CreateVersion7(),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = displayName,
                IsActive = true,
                LockoutEnabled = true,
                CreatedAt = now
            };

            var result = await userManager.CreateAsync(user, DemoPassword);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create demo user {email}: {Describe(result)}");
            }
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            var roleResult = await userManager.AddToRoleAsync(user, role);
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not add demo user {email} to role {role}: {Describe(roleResult)}");
            }
        }

        return user;
    }

    private async Task<Ticket?> CreateDemoTicketAsync(
        ResolveDeskDbContext context,
        Guid customerId,
        Guid categoryId,
        string title,
        string description,
        DateTimeOffset createdAt,
        Priority priority,
        IReadOnlyDictionary<Priority, SlaPolicy> policies,
        CancellationToken cancellationToken)
    {
        var exists = await context.Tickets.AnyAsync(
            ticket => ticket.CustomerId == customerId && ticket.Title == title,
            cancellationToken);
        if (exists)
        {
            return null;
        }

        var ticket = Ticket.Create(
            title,
            description,
            categoryId,
            customerId,
            createdAt,
            policies[Priority.Normal]);
        if (priority != Priority.Normal)
        {
            ticket.ChangePriority(priority, policies[priority], createdAt);
        }

        context.Tickets.Add(ticket);
        AddDemoEvent(context, ticket.Id, customerId, TicketEventType.Created, null, title, createdAt);
        return ticket;
    }

    private static void AddDemoComment(
        ResolveDeskDbContext context,
        Ticket ticket,
        Guid authorId,
        string body,
        bool isInternal,
        DateTimeOffset createdAt) =>
        context.TicketComments.Add(new TicketComment
        {
            Id = Guid.CreateVersion7(),
            TicketId = ticket.Id,
            AuthorId = authorId,
            Body = body,
            IsInternal = isInternal,
            CreatedAt = createdAt
        });

    private static void AddDemoEvent(
        ResolveDeskDbContext context,
        Guid ticketId,
        Guid? actorId,
        TicketEventType type,
        string? oldValue,
        string? newValue,
        DateTimeOffset createdAt) =>
        context.TicketEvents.Add(new TicketEvent
        {
            Id = Guid.CreateVersion7(),
            TicketId = ticketId,
            ActorId = actorId,
            Type = type,
            OldValue = oldValue,
            NewValue = newValue,
            CreatedAt = createdAt
        });

    private static string Describe(IdentityResult result) =>
        string.Join(", ", result.Errors.Select(error => $"{error.Code}: {error.Description}"));
}
