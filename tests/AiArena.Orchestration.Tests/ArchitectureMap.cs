using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiArena.Core.Games;
using AiArena.Games;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Persistence;
using AiArena.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AiArena.Orchestration.Tests;

/// <summary>A block of the arena on the explorable map.</summary>
/// <param name="Kind">service, setting, table, route, page, game or external.</param>
/// <param name="Domain">The feature it belongs to, which colours it.</param>
/// <param name="Description">Its line in docs/architecture.md.</param>
/// <param name="Files">Where it is, from the repository root.</param>
public sealed record MapNode(string Id, string Label, string Kind, string Domain, string Description, IReadOnlyList<string> Files);

/// <param name="Kind">uses (a service needs another), stores (reads or writes a table), serves (a route calls a service), calls (a page calls a route), plays (a game).</param>
public sealed record MapEdge(string From, string To, string Kind);

public sealed record ArenaMap(IReadOnlyList<MapNode> Nodes, IReadOnlyList<MapEdge> Edges);

/// <summary>
/// Builds the explorable map of the arena from the code itself: the services the server
/// registers and what their constructors ask for, the tables each one reads, the services each
/// API route calls, the routes each page calls. Descriptions come from docs/architecture.md.
/// </summary>
public static partial class ArchitectureMap
{
    public const string FileName = "architecture-map.json";

    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AiArena.sln")))
                return dir.FullName;
        throw new InvalidOperationException("AiArena.sln not found above the test folder.");
    }

    public static string MapPath => Path.Combine(Root, "src", "AiArena.Server", FileName);

    private sealed class NoPublisher : IChannelPublisher
    {
        public Task MatchStartedAsync(MatchTimeline header, bool isReplay, CancellationToken ct) => Task.CompletedTask;
        public Task ItemsAsync(IReadOnlyList<TimelineItem> items, CancellationToken ct) => Task.CompletedTask;
        public Task MatchEndedAsync(MatchTimeline result, CancellationToken ct) => Task.CompletedTask;
    }

    /// <summary>The services the server registers, as the server does.</summary>
    public static IServiceCollection Services() => new ServiceCollection()
        .AddArena(TestArena.Defaults(), "sqlite", "Data Source=:memory:", PricingCatalog.CreateDefault())
        .AddChannel<NoPublisher>(new BroadcastSettings())
        .AddBetting(new Betting.BettingSettings(), new Betting.TwitchSettings());

    public static string Json(ArenaMap map) => JsonSerializer.Serialize(map, new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    }).ReplaceLineEndings("\n") + "\n";

    public static ArenaMap Build()
    {
        var doc = File.ReadAllText(Path.Combine(Root, "docs", "architecture.md"));
        var descriptions = Descriptions(doc);
        var sources = Directory.GetFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains("Migrations"))
            .ToDictionary(f => Rel(f), File.ReadAllText);
        var nodes = new Dictionary<string, MapNode>();
        var edges = new HashSet<MapEdge>();

        string Describe(string name) => descriptions.GetValueOrDefault(name, "");
        List<string> FilesOf(string type) => sources.Where(s => Regex.IsMatch(s.Value, $@"\b(class|record|interface) {Regex.Escape(type)}\b")).Select(s => s.Key).Order().ToList();
        void Add(string id, string label, string kind, string domain, string description, IReadOnlyList<string> files) =>
            nodes.TryAdd(id, new MapNode(id, label, kind, domain, description, files));
        void Link(string from, string to, string kind)
        {
            if (from != to)
                edges.Add(new MapEdge(from, to, kind));
        }

        // Outside the arena.
        Add("ext:ai", "Fournisseurs d'IA", "external", "ia", "Anthropic, OpenAI, Google, Mistral, xAI… appelés par HTTP avec les clés de l'environnement.", []);
        Add("ext:twitch", "Twitch", "external", "paris", "La chaîne Twitch : vidéo (RTMP, envoyée par le streamer), API Helix (prédictions, titre, clips, récompenses) et EventSub (chat, récompenses).", []);
        Add("ext:discord", "Discord", "external", "diffusion", "Le salon Discord prévenu quand une nouvelle partie passe à l'antenne (webhook).", []);

        // Games.
        foreach (var module in GameCatalog.Modules.All)
        {
            var name = module.GetType().Name;
            var folder = (Path.GetDirectoryName(FilesOf(name).FirstOrDefault() ?? "") ?? "").Replace('\\', '/');
            Add($"game:{module.Definition.GameType}", module.Definition.GameType, "game", "jeux", Describe(module.Definition.GameType),
                sources.Keys.Where(k => k.StartsWith(folder + "/", StringComparison.Ordinal)).Order().ToList());
        }

        // Services: one node per implementation; an interface points to what implements it.
        var services = Services();
        var test = typeof(ArchitectureMap).Assembly;
        var nodeOf = new Dictionary<Type, string>();
        foreach (var d in services)
        {
            var type = d.ImplementationType is { } impl && impl.Assembly != test ? impl : d.ServiceType;
            if (type.IsInterface && Implementation(type) is { } only)
                type = only; // Registered with a factory: the class that implements it.
            if (type.Namespace?.StartsWith("AiArena", StringComparison.Ordinal) != true)
                continue;
            if (type.IsInterface && type == typeof(IChannelPublisher))
                continue; // The server's SignalRChannelPublisher, added below.
            var id = $"svc:{type.Name}";
            var setting = type.Name.EndsWith("Settings", StringComparison.Ordinal) || type == typeof(PricingCatalog) || type == typeof(ArenaVersion);
            Add(id, type.Name, setting ? "setting" : "service", DomainOf(type.Name, type.Namespace), Describe(type.Name), FilesOf(type.Name));
            nodeOf[d.ServiceType] = id;
            nodeOf[type] = id;
        }
        nodeOf[typeof(IChannelPublisher)] = "svc:SignalRChannelPublisher";
        // An interface several services implement leads to each of them.
        foreach (var contract in nodeOf.Keys.Where(t => t.IsInterface && nodeOf[t] == $"svc:{t.Name}").ToList())
            foreach (var impl in Implementations(contract).Where(nodeOf.ContainsKey))
                Link(nodeOf[contract], nodeOf[impl], "calls");

        // A service's dependencies are its constructor's parameters.
        foreach (var type in nodeOf.Keys.Where(t => !t.IsInterface && !t.IsAbstract).Distinct())
        {
            var from = nodeOf[type];
            var ctor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
            foreach (var p in ctor?.GetParameters() ?? [])
                LinkParameter(from, p.ParameterType);
        }
        // Registered with a factory: what the factory passes.
        Link("svc:MatchStore", "svc:ArenaVersion", "uses");

        void LinkParameter(string from, Type parameter)
        {
            if (parameter.IsGenericType && parameter.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                parameter = parameter.GetGenericArguments()[0];
            if (nodeOf.TryGetValue(parameter, out var to))
                Link(from, to, "uses");
            else if (parameter == typeof(HttpClient))
                Link(from, from.Contains("Twitch") ? "ext:twitch" : from.Contains("Discord") ? "ext:discord" : "ext:ai", "calls");
            else if (parameter == typeof(GameModuleCatalog) || parameter == typeof(GameRegistry))
                foreach (var g in nodes.Keys.Where(k => k.StartsWith("game:", StringComparison.Ordinal)))
                    Link(from, g, "plays");
        }
        foreach (var id in nodes.Keys.Where(k => k.StartsWith("svc:", StringComparison.Ordinal)).ToList())
            if (edges.Any(e => e.From == id && e.To == "svc:GameModuleCatalog"))
                foreach (var g in nodes.Keys.Where(k => k.StartsWith("game:", StringComparison.Ordinal)))
                    Link("svc:GameModuleCatalog", g, "plays");

        // Tables, and the services that use them (db.Matches, .Include(m => m.Seats)).
        var tables = typeof(ArenaDbContext).GetProperties()
            .Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
            .Select(p => p.Name).ToList();
        foreach (var table in tables)
            Add($"table:{table}", table, "table", DomainOf(table, null), Describe(table), ["src/AiArena.Orchestration/Persistence/ArenaDbContext.cs"]);
        foreach (var table in tables)
            Link("svc:ArenaDbContext", $"table:{table}", "stores");
        foreach (var node in nodes.Values.Where(n => n.Kind is "service" or "setting").ToList())
        {
            var text = string.Concat(node.Files.Select(f => Body(sources[f], node.Label)));
            foreach (var table in tables)
                if (Regex.IsMatch(text, $@"\bdb\.{table}\b|\.Include\(\w+ => \w+\.{table}\)|\.Set<\w*{table.TrimEnd('s')}\w*>\(\)"))
                    Link(node.Id, $"table:{table}", "stores");
        }

        // The server's own classes.
        var server = sources.Where(s => s.Key.StartsWith("src/AiArena.Server/", StringComparison.Ordinal)).ToList();
        foreach (var (file, text) in server)
            foreach (Match m in ServerClass().Matches(text))
            {
                var name = m.Groups[1].Value;
                if (name.EndsWith("Api", StringComparison.Ordinal))
                    continue; // The routes it declares are on the map.
                Add($"svc:{name}", name, "service", DomainOf(name, null), Describe(name), [file]);
                foreach (Match p in PrimaryParameter().Matches(m.Groups[2].Value))
                {
                    var type = p.Groups[1].Value;
                    var target = type.StartsWith("IHubContext<", StringComparison.Ordinal) ? $"svc:{type[12..^1]}" : nodeOf.FirstOrDefault(n => n.Key.Name == type).Value;
                    if (target is not null)
                        Link($"svc:{name}", target, "uses");
                }
            }

        // API routes, grouped by feature (/api/admin/reports/{id} is /api/admin/reports), and the services their handlers ask for.
        var api = string.Join("\n", server.Where(s => s.Key.EndsWith("ArenaApi.cs") || s.Key.EndsWith("Program.cs")).Select(s => s.Value));
        foreach (Match m in Route().Matches(api))
        {
            var (group, path) = (m.Groups[1].Value, m.Groups[2].Value);
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var route = group switch
            {
                "admin" => $"/api/admin/{segments.FirstOrDefault()}",
                "api" => $"/api/{segments.FirstOrDefault()}",
                _ => "/" + string.Join('/', segments.TakeWhile(s => !s.StartsWith('{'))),
            };
            var id = $"route:{route}";
            Add(id, route, "route", DomainOf(route, null), Describe(route), ["src/AiArena.Server/" + (m.Value.Contains("MapHub") || m.Value.Contains("HealthChecks") ? "Program.cs" : "ArenaApi.cs")]);
            foreach (Match p in HandlerParameter().Matches(m.Groups[3].Value))
            {
                var type = p.Groups[1].Value.Split('.').Last();
                if (nodeOf.FirstOrDefault(n => n.Key.Name == type).Value is { } target)
                    Link(id, target, "serves");
                else if (type is "GameModuleCatalog" or "GameRegistry")
                    LinkParameter(id, typeof(GameModuleCatalog));
            }
            if (m.Value.Contains("MapHub"))
                Link(id, "svc:ChannelHub", "serves");
            if (m.Value.Contains("HealthChecks"))
                Link(id, "svc:ArenaHealthCheck", "serves");
        }
        Link("route:/twitch/callback", "svc:TwitchConnection", "serves");

        // Site pages and the routes they call (directly, or through web/src/api.ts).
        var apiTs = File.ReadAllText(Path.Combine(Root, "web", "src", "api.ts"));
        var helpers = ApiHelper().Matches(apiTs).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var pageFiles = Directory.GetFiles(Path.Combine(Root, "web", "src", "pages"), "*.tsx")
            .Select(f => (Id: $"page:{Path.GetFileName(f)}", Label: Path.GetFileName(f), Files: (IReadOnlyList<string>)[Rel(f)]))
            .Append(("page:extension", "Extension Twitch", Directory.GetFiles(Path.Combine(Root, "web", "src", "extension")).Select(Rel).Order().ToList()));
        foreach (var (id, label, files) in pageFiles)
        {
            Add(id, label, "page", DomainOf(label, null), Describe(label == "Extension Twitch" ? "web/src/extension/" : label), files);
            var text = string.Concat(files.Select(f => File.ReadAllText(Path.Combine(Root, f))));
            var called = PageRoute().Matches(text).Select(m => m.Groups[1].Value)
                .Concat(ApiCall().Matches(text).Select(m => helpers.GetValueOrDefault(m.Groups[1].Value)).OfType<string>());
            if (text.Contains("useChannel(", StringComparison.Ordinal))
                called = called.Append("/hubs/channel");
            foreach (var path in called)
            {
                var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var route = segments switch
                {
                    ["api", "admin", var f, ..] => $"/api/admin/{f}",
                    ["api", var f, ..] => $"/api/{f}",
                    _ => path,
                };
                route = Regex.Replace(route, @"[$?{].*$", "");
                if (nodes.ContainsKey($"route:{route}"))
                    Link(id, $"route:{route}", "calls");
            }
        }
        // The stream scene is filmed and sent to Twitch.
        Link("page:Stream.tsx", "ext:twitch", "calls");
        Link("page:extension", "ext:twitch", "calls");
        // The extension runs on Twitch's domain: the server lets it in.
        Link("page:extension", "svc:ExtensionCors", "calls");

        var ordered = nodes.Values.OrderBy(n => n.Kind).ThenBy(n => n.Id, StringComparer.Ordinal).ToList();
        var known = nodes.Keys.ToHashSet();
        return new ArenaMap(ordered, edges.Where(e => known.Contains(e.From) && known.Contains(e.To))
            .OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).ToList());
    }

    /// <summary>The only class of the arena that implements an interface, if there is one.</summary>
    private static Type? Implementation(Type contract)
    {
        var found = Implementations(contract);
        return found.Count == 1 ? found[0] : null;
    }

    private static List<Type> Implementations(Type contract) => AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name?.StartsWith("AiArena.", StringComparison.Ordinal) == true && !a.GetName().Name!.EndsWith(".Tests", StringComparison.Ordinal))
        .SelectMany(a => a.GetTypes())
        .Where(t => contract.IsAssignableFrom(t) && t is { IsInterface: false, IsAbstract: false })
        .ToList();

    /// <summary>The part of a file that declares a type: from its declaration to the next top-level one.</summary>
    private static string Body(string file, string type)
    {
        var start = Regex.Match(file, $@"^\S.*\b(class|record|interface) {Regex.Escape(type)}\b", RegexOptions.Multiline);
        if (!start.Success)
            return "";
        var next = Regex.Match(file[(start.Index + start.Length)..], @"^(public|internal|file|sealed|static|abstract|\[).*", RegexOptions.Multiline);
        return next.Success ? file.Substring(start.Index, start.Length + next.Index) : file[start.Index..];
    }

    private static string Rel(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    /// <summary>The descriptions of docs/architecture.md's catalogue: the last cell of each row, for every name of its first cell.</summary>
    public static Dictionary<string, string> Descriptions(string doc)
    {
        var result = new Dictionary<string, string>();
        foreach (var line in doc.Split('\n'))
        {
            var cells = line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (!line.TrimStart().StartsWith('|') || cells.Length < 2 || cells[0].StartsWith("---"))
                continue;
            var description = Regex.Replace(cells[^1], "`([^`]*)`", "$1");
            foreach (Match name in Regex.Matches(cells[0], "`([^`]+)`"))
                result.TryAdd(name.Groups[1].Value, description);
        }
        foreach (Match m in Regex.Matches(doc, @"^(?:- )?([^\n:]*`([^`]+)`[^\n:]*) : (.+)$", RegexOptions.Multiline))
            result.TryAdd(m.Groups[2].Value, m.Groups[3].Value.Trim());
        return result;
    }

    /// <summary>The feature a block belongs to, from its name, namespace or route.</summary>
    public static string DomainOf(string name, string? ns)
    {
        bool Has(params string[] words) => words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase) || ns?.Contains(w, StringComparison.Ordinal) == true);
        if (Has("Eval", "Scenario")) return "evaluations";
        if (Has("Report", "Version")) return "rapports";
        if (Has("Betting", "betting", "Bettor", "bettors", "Twitch", "twitch", "Wish", "clips", "Clips", "followers")) return "paris";
        if (Has("Broadcast", "Channel", "channel", "Live", "Stream", "skip", "Extension", "Discord") || name == "/r") return "diffusion";
        if (Has("Providers", "Pricing", "Model", "models", "Agent")) return "ia";
        if (Has("Game", "setup", "werewolf")) return "jeux";
        if (Has("Match", "Seat", "Action", "Event", "Roster", "Budget", "Lineup", "Orchestrator", "matches", "roster", "budget", "stats", "behavior", "Lists", "Replay"))
            return "parties";
        return "socle";
    }

    [GeneratedRegex(@"^(?:public |internal )?(?:sealed |static )*(?:partial )?class (\w+)(\([^)]*\))?", RegexOptions.Multiline)]
    private static partial Regex ServerClass();

    [GeneratedRegex(@"([\w.<>]+) \w+(?:,|\))")]
    private static partial Regex PrimaryParameter();

    [GeneratedRegex(@"\b(admin|api|app)\.Map(?:Get|Post|Put|Patch|Delete|Hub<\w+>|HealthChecks)\(""([^""]+)""(?:,\s*(?:async\s*)?\(([^)]*)\))?")]
    private static partial Regex Route();

    [GeneratedRegex(@"([\w.]+\??) \w+\s*(?:,|$)")]
    private static partial Regex HandlerParameter();

    [GeneratedRegex(@"^\s*(\w+):\s*\([^)]*\)\s*=>[^`""]*[`""](/api/[^`""]*)", RegexOptions.Multiline)]
    private static partial Regex ApiHelper();

    [GeneratedRegex(@"\bapi\.(\w+)\(")]
    private static partial Regex ApiCall();

    [GeneratedRegex(@"[`""](/(?:api|hubs)/[^`""]*)")]
    private static partial Regex PageRoute();
}
