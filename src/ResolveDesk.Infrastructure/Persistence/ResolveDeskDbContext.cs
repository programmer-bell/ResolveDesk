using Microsoft.EntityFrameworkCore;
using ResolveDesk.Domain.Categories;
using ResolveDesk.Domain.Sla;

namespace ResolveDesk.Infrastructure.Persistence;

/// <summary>
/// The EF Core context for ResolveDesk. DbSet properties are added as entities arrive.
/// </summary>
public sealed class ResolveDeskDbContext(DbContextOptions<ResolveDeskDbContext> options) : DbContext(options)
{
    public DbSet<Category> Categories => Set<Category>();

    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ResolveDeskDbContext).Assembly);
    }
}
