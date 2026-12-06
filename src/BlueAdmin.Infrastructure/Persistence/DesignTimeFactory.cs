using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BlueAdmin.Infrastructure.Persistence;

/// <summary>Used by <c>dotnet ef migrations</c> only (no database is contacted).</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<BlueAdminDbContext>
{
    public BlueAdminDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<BlueAdminDbContext>()
            .UseNpgsql("Host=localhost;Database=blueadmin", o => o.MigrationsHistoryTable("__ef_migrations", "public"))
            .UseSnakeCaseNamingConvention()
            .Options);
}
