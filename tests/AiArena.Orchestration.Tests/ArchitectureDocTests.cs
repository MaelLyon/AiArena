using System.Text.RegularExpressions;
using AiArena.Games;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Persistence;
using AiArena.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AiArena.Orchestration.Tests;

/// <summary>
/// Keeps docs/architecture.md true: every service, table, API route, site page and game the
/// code has must be named there. A failure lists what to add.
/// </summary>
public partial class ArchitectureDocTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Doc = File.ReadAllText(Path.Combine(Root, "docs", "architecture.md"));

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AiArena.sln")))
                return dir.FullName;
        throw new InvalidOperationException("AiArena.sln not found above the test folder.");
    }

    private static void AllNamed(IEnumerable<string> names, string what, Func<string, string> asWritten)
    {
        var missing = names.Distinct().Where(n => !Doc.Contains(asWritten(n), StringComparison.Ordinal)).OrderBy(n => n).ToList();
        Assert.True(missing.Count == 0, $"docs/architecture.md does not name these {what}: {string.Join(", ", missing.Select(asWritten))}");
    }

    private sealed class NoPublisher : IChannelPublisher
    {
        public Task MatchStartedAsync(MatchTimeline header, bool isReplay, CancellationToken ct) => Task.CompletedTask;
        public Task ItemsAsync(IReadOnlyList<TimelineItem> items, CancellationToken ct) => Task.CompletedTask;
        public Task MatchEndedAsync(MatchTimeline result, CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public void Every_registered_service_is_on_the_map()
    {
        var services = new ServiceCollection()
            .AddArena(TestArena.Defaults(), "sqlite", "Data Source=:memory:", PricingCatalog.CreateDefault())
            .AddChannel<NoPublisher>(new BroadcastSettings())
            .AddBetting(new Betting.BettingSettings(), new Betting.TwitchSettings());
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

    [GeneratedRegex(@"^(?:public |internal )?(?:sealed |static )*(?:partial )?class (\w+)", RegexOptions.Multiline)]
    private static partial Regex ServerClass();

    [GeneratedRegex(@"\b(admin|api|app)\.Map(?:Get|Post|Put|Patch|Delete|Hub<\w+>|HealthChecks)\(""([^""]+)""")]
    private static partial Regex Route();

    [GeneratedRegex(@"page === ""(\w*)""")]
    private static partial Regex PageRoute();
}
