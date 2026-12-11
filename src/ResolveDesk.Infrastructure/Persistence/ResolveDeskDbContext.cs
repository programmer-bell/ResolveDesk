using Microsoft.EntityFrameworkCore;

namespace ResolveDesk.Infrastructure.Persistence;

/// <summary>
/// The EF Core context for ResolveDesk. DbSet properties are added as entities arrive.
/// </summary>
public sealed class ResolveDeskDbContext(DbContextOptions<ResolveDeskDbContext> options) : DbContext(options)
{
}
