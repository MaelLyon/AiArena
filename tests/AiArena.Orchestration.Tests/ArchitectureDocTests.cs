using System.Text.RegularExpressions;
using AiArena.Games;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration.Tests;

/// <summary>
/// Keeps docs/architecture.md true: every service, table, API route, site page and game the
/// code has must be named there. A failure lists what to add.
/// </summary>
public partial class ArchitectureDocTests
{
    private static readonly string Root = ArchitectureMap.Root;
    private static readonly string Doc = File.ReadAllText(Path.Combine(Root, "docs", "architecture.md"));

    private static void AllNamed(IEnumerable<string> names, string what, Func<string, string> asWritten)
    {
        var missing = names.Distinct().Where(n => !Doc.Contains(asWritten(n), StringComparison.Ordinal)).OrderBy(n => n).ToList();
        Assert.True(missing.Count == 0, $"docs/architecture.md does not name these {what}: {string.Join(", ", missing.Select(asWritten))}");
    }

    [Fact]
    public void Every_registered_service_is_on_the_map()
    {
        var services = ArchitectureMap.Services();
        var test = typeof(ArchitectureDocTests).Assembly;
        var names = services
            .Select(d => d.ImplementationType is { } type && type.Assembly != test ? type : d.ServiceType)
            .Where(t => t.Namespace?.StartsWith("AiArena", StringComparison.Ordinal) == true)
            .Select(t => t.Name);
        AllNamed(names, "services", n => $"`{n}`");
    }

    [Fact]
    public void Every_server_class_is_on_the_map()
    {
        var names = Directory.GetFiles(Path.Combine(Root, "src", "AiArena.Server"), "*.cs")
            .SelectMany(f => ServerClass().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value));
        AllNamed(names, "server classes", n => $"`{n}`");
    }

    [Fact]
    public void Every_table_is_on_the_map()
    {
        var names = typeof(ArenaDbContext).GetProperties()
            .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
            .Select(p => p.Name);
        AllNamed(names, "tables", n => $"`{n}`");
    }

    [Fact]
    public void Every_api_route_is_on_the_map()
    {
        var api = File.ReadAllText(Path.Combine(Root, "src", "AiArena.Server", "ArenaApi.cs"))
                  + File.ReadAllText(Path.Combine(Root, "src", "AiArena.Server", "Program.cs"));
        var routes = Route().Matches(api).Select(m =>
        {
            var (group, path) = (m.Groups[1].Value, m.Groups[2].Value);
            // The first segment names the feature: /api/admin/reports/{id} is under /api/admin/reports.
            var first = path.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            return group switch
            {
                "admin" => $"/api/admin/{first}",
                "api" => $"/api/{first}",
                _ => "/" + string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries).TakeWhile(s => !s.StartsWith('{'))),
            };
        });
        AllNamed(routes, "API routes", n => $"`{n}`");
    }

    [Fact]
    public void Every_site_page_and_route_is_on_the_map()
    {
        var pages = Directory.GetFiles(Path.Combine(Root, "web", "src", "pages"), "*.tsx").Select(Path.GetFileName);
        AllNamed(pages!, "pages", n => $"`{n}`");
        var main = File.ReadAllText(Path.Combine(Root, "web", "src", "main.tsx"));
        var routes = PageRoute().Matches(main).Select(m => m.Groups[1].Value);
        AllNamed(routes, "site routes", n => $"`#/{n}");
    }

    [Fact]
    public void Every_game_is_on_the_map() =>
        AllNamed(GameCatalog.Modules.All.SelectMany(m => new[] { m.Definition.GameType, m.GetType().Name }), "games", n => $"`{n}`");

    /// <summary>
    /// The explorable map (admin, "Carte" tab) is generated from the code. When it is out of date
    /// this test writes the new one and fails once: commit src/AiArena.Server/architecture-map.json.
    /// </summary>
    [Fact]
    public void The_explorable_map_matches_the_code()
    {
        var json = ArchitectureMap.Json(ArchitectureMap.Build());
        var saved = File.Exists(ArchitectureMap.MapPath) ? File.ReadAllText(ArchitectureMap.MapPath).ReplaceLineEndings("\n") : "";
        if (saved == json)
            return;
        File.WriteAllText(ArchitectureMap.MapPath, json);
        Assert.Fail($"The map was out of date: {ArchitectureMap.FileName} was written again, commit it.");
    }

    [Fact]
    public void Every_block_of_the_map_is_described()
    {
        var map = ArchitectureMap.Build();
        var bare = map.Nodes.Where(n => n.Description.Length == 0).Select(n => n.Label).ToList();
        Assert.True(bare.Count == 0, $"No description in docs/architecture.md for: {string.Join(", ", bare)}");
        var lonely = map.Nodes.Where(n => !map.Edges.Any(e => e.From == n.Id || e.To == n.Id)).Select(n => n.Id).ToList();
        Assert.True(lonely.Count == 0, $"Not linked to anything on the map: {string.Join(", ", lonely)}");
    }

    [GeneratedRegex(@"^(?:public |internal )?(?:sealed |static )*(?:partial )?class (\w+)", RegexOptions.Multiline)]
    private static partial Regex ServerClass();

    [GeneratedRegex(@"\b(admin|api|app)\.Map(?:Get|Post|Put|Patch|Delete|Hub<\w+>|HealthChecks)\(""([^""]+)""")]
    private static partial Regex Route();

    [GeneratedRegex(@"page === ""(\w*)""")]
    private static partial Regex PageRoute();
}
