using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ResolveDesk.Infrastructure.Persistence;

/// <summary>
/// Lets the dotnet-ef tool create the context without starting the web app.
/// Migrations never connect to the database; database update does.
/// </summary>
public sealed class ResolveDeskDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ResolveDeskDbContext>
{
    public ResolveDeskDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? throw new InvalidOperationException(
                "ConnectionStrings__Default is not set. Run dotnet ef through docker compose, which provides it.");

        var options = new DbContextOptionsBuilder<ResolveDeskDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new ResolveDeskDbContext(options);
    }
}
