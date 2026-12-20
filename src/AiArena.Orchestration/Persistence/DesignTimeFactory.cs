using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AiArena.Orchestration.Persistence;

/// <summary>
/// Used by `dotnet ef migrations add` only. Migrations target PostgreSQL, the production
/// database; SQLite (local development) creates its schema directly. No connection is opened.
/// </summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ArenaDbContext>
{
    public ArenaDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ArenaDbContext>().UseNpgsql("Host=localhost;Database=arena").Options);
}
