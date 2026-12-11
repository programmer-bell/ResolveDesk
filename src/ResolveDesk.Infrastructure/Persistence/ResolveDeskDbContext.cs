using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ResolveDesk.Domain.Categories;
using ResolveDesk.Domain.Sla;
using ResolveDesk.Domain.Tickets;
using ResolveDesk.Infrastructure.Identity;

namespace ResolveDesk.Infrastructure.Persistence;

/// <summary>
/// The EF Core context for ResolveDesk. Identity and our own tables share one database.
/// </summary>
public sealed class ResolveDeskDbContext(DbContextOptions<ResolveDeskDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Category> Categories => Set<Category>();

    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();

    public DbSet<Ticket> Tickets => Set<Ticket>();

    public DbSet<TicketEvent> TicketEvents => Set<TicketEvent>();

    public DbSet<TicketComment> TicketComments => Set<TicketComment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Ticket numbers are public and must never be reused, so they come from a sequence.
        modelBuilder.HasSequence<long>("ticket_number_seq").StartsAt(1001).IncrementsBy(1);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ResolveDeskDbContext).Assembly);

        // snake_case table names, as in docs/DATABASE.md. Identity's column names stay as generated.
        modelBuilder.Entity<ApplicationUser>().ToTable("users");
        modelBuilder.Entity<IdentityRole<Guid>>().ToTable("roles");
        modelBuilder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        modelBuilder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        modelBuilder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        modelBuilder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");
        modelBuilder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
    }
}
