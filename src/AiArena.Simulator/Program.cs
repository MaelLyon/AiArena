using System.Globalization;
using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Core.Randomness;
using AiArena.Games;
using AiArena.Games.Werewolf;
using AiArena.Providers;

// Plays Werewolf and prints the omniscient transcript of the first game, writes its replay
// JSON to replays/ and checks that the replay reproduces every event.
//
//   --players 8            number of players (5-12)
//   --seed 42              base seed (random by default)
//   --games 1              number of games
//   --seats a,b,...        one model per seat: "random", "fake" (talks, free) or provider:model[@effort]
//                          (anthropic, openai, gemini, deepseek, openrouter); missing seats are random
//   --lang fr              language of the players' messages
//   --personality neutral  one for everyone, or a comma list per seat
//   --memory full          full | none | window:N
//   --max-cost 1.0         cost ceiling per game in USD
//   --pricing prices.json  extra model prices (USD per million tokens)
//   --discussion 240       day discussion length in virtual seconds
//   --options a=1,b=2      any other game options, e.g. veilleur=true
//   --veilleur URL         service that says who wants to speak (see deploy/veilleur)
//   --show-prompt          print the prompt of the first decision and exit (no model call)
//
// Real models cost money: the seats you name are called for every decision of every game.

var options = ParseArgs(args);
var players = Int("players", 8);
var seed = options.TryGetValue("seed", out var seedText) ? ulong.Parse(seedText, CultureInfo.InvariantCulture) : (ulong)Random.Shared.NextInt64();
var games = Int("games", 1);
var seatSpecs = List("seats");
var personalities = List("personality");
var language = options.GetValueOrDefault("lang", "fr");
var memory = MemoryPolicy.Parse(options.GetValueOrDefault("memory", "full"));
decimal? maxCost = options.TryGetValue("max-cost", out var costText) ? decimal.Parse(costText, CultureInfo.InvariantCulture) : null;

var pricing = PricingCatalog.CreateDefault();
if (options.TryGetValue("pricing", out var pricingFile))
    pricing.LoadOverrides(pricingFile);

using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
var factory = new ChatModelFactory(http, pricing);
var definition = GameCatalog.CreateRegistry().Get(WerewolfDefinition.Type);
var prompter = GameCatalog.CreatePrompter(WerewolfDefinition.Type);
var runner = new MatchRunner(new MatchRunnerOptions {
    MaxCostUsd = maxCost,
    DecisionTimeout = TimeSpan.FromMinutes(3),
    FloorArbiter = options.TryGetValue("veilleur", out var veilleur)
        ? new VeilleurArbiter(http, new Uri(veilleur), Environment.GetEnvironmentVariable("VEILLE_JETON"))
        : null,
});
var gameOptions = new Dictionary<string, string>();
if (options.TryGetValue("discussion", out var discussion))
    gameOptions[WerewolfOptions.DiscussionSecondsKey] = discussion;
foreach (var option in List("options"))
    gameOptions[option.Split('=', 2)[0]] = option.Split('=', 2)[1];

if (options.ContainsKey("show-prompt"))
{
    // Prints the prompt of the first decision of the game, without calling any model.
    var configuration = new GameConfiguration(WerewolfDefinition.Type, players, seed, gameOptions);
    var engine = definition.Create(configuration);
    var request = engine.PendingDecisions[0];
    var context = new DecisionContext(request.Player, configuration, request, engine.GetPrivateState(request.Player),
        engine.EventsVisibleTo(request.Player).ToList());
    var profile = new AgentProfile(language, personalities.FirstOrDefault() ?? "neutral", memory);
    Console.WriteLine("===== SYSTEM =====\n" + prompter.BuildSystemPrompt(context, profile));
    Console.WriteLine("\n===== HISTORY =====\n" + string.Join("\n---\n", prompter.RenderHistory(context, memory.Apply(context.VisibleEvents))));
    Console.WriteLine("\n===== INSTRUCTION =====\n" + prompter.BuildInstruction(context, profile));
    return;
}

var outcomes = new Dictionary<string, int>();
var totalUsage = ModelUsage.None;
var debates = new List<(int Calls, int Messages, int Named, int Silent)>();
var lost = 0;

for (var game = 0; game < games; game++)
{
    var gameSeed = DeterministicRandom.Derive(seed, (ulong)game);
    var configuration = new GameConfiguration(WerewolfDefinition.Type, players, gameSeed, gameOptions);
    var engine = definition.Create(configuration);
    var agents = Enumerable.Range(0, players).Select(seat => CreateAgent(seat, gameSeed)).ToList();

    if (game == 0)
    {
        Console.WriteLine($"Seed {gameSeed}");
        for (var seat = 0; seat < players; seat++)
            Console.WriteLine($"  {WerewolfPrompter.SeatName(seat),-10} {agents[seat].Descriptor.Provider}:{agents[seat].Descriptor.Model}"
                + (agents[seat].Descriptor.Personality is { } p ? $" ({p})" : ""));
        Console.WriteLine();
    }

    Func<GameEvent, Task>? print = game == 0 ? e => { Console.WriteLine(Describe(e)); return Task.CompletedTask; } : null;
    MatchRecord record;
    try
    {
        record = await runner.RunAsync(engine, agents, print);
    }
    catch (MatchBudgetExceededException ex)
    {
        Console.WriteLine($"\nPartie {game} arrêtée : {ex.Message}");
        totalUsage = totalUsage.Add(ex.Spent);
        continue;
    }

    outcomes[record.Result.Outcome] = outcomes.GetValueOrDefault(record.Result.Outcome) + 1;
    totalUsage = totalUsage.Add(record.TotalUsage);
    MeasureDebates(record);
    if (!MatchReplayer.Verify(definition, record))
        throw new InvalidOperationException($"Replay mismatch for seed {gameSeed}.");

    if (game == 0)
    {
        Directory.CreateDirectory("replays");
        var path = Path.Combine("replays", $"werewolf-{gameSeed}.json");
        await File.WriteAllTextAsync(path, ArenaJson.Serialize(record));
        Console.WriteLine();
        Console.WriteLine($"Résultat : {record.Result.Outcome} ({record.Result.Reason})");
        Console.WriteLine($"{record.Actions.Count} décisions, {record.Actions.Count(a => a.IsFallback)} de repli, {record.Events.Count} événements, replay vérifié -> {path}");
        PrintUsage(record);
    }
}

if (games > 1)
{
    Console.WriteLine();
    Console.WriteLine($"{games} parties :");
    foreach (var (outcome, count) in outcomes.OrderByDescending(o => o.Value))
        Console.WriteLine($"  {outcome,-11} {count,5}  ({100.0 * count / games:0.0} %)");
}
if (debates.Count > 0)
{
    Console.WriteLine($"\n{debates.Count} débats de jour, en moyenne : {debates.Average(d => d.Calls):0.0} appels aux joueurs, {debates.Average(d => d.Messages):0.0} messages, "
        + $"{debates.Sum(d => d.Calls) / (double)Math.Max(1, debates.Sum(d => d.Messages)):0.00} appels par message, {debates.Average(d => d.Silent):0.0} joueurs muets.");
    Console.WriteLine($"Réponses quand un joueur est nommé : {100.0 * debates.Sum(d => d.Named) / Math.Max(1, debates.Sum(d => d.Messages)):0} % des messages. Pannes du Veilleur : {lost}.");
}
if (totalUsage.Calls > 0)
    Console.WriteLine($"\nCoût total : {FormatCost(totalUsage)} pour {totalUsage.Calls} appels");

return;

// Replays the match to count, for each day debate, the players asked and the messages.
void MeasureDebates(MatchRecord record)
{
    var engine = definition.Create(record.Configuration);
    var calls = new Dictionary<int, int>();
    foreach (var recorded in record.Actions)
    {
        if (recorded.Action.Kind == FloorActions.Unavailable) lost++;
        var request = engine.PendingDecisions.First(r => r.Player == recorded.Action.Actor);
        if (request.Kind == WerewolfDecisions.DayDiscussion)
            calls[engine.Events[^1].Round] = calls.GetValueOrDefault(engine.Events[^1].Round) + 1;
        engine.Apply(recorded.Action);
    }
    foreach (var (round, count) in calls)
    {
        var events = record.Events.Where(e => e.Round == round && e.Phase == WerewolfPhases.Day).ToList();
        var speeches = events.Where(e => e.Type == WerewolfEvents.Speech).ToList();
        // A named player speaks within the next two messages.
        var answered = speeches.Where((s, i) => speeches.Skip(i + 1).Take(2)
            .Any(next => next.Actor != s.Actor && s.Text!.Contains(WerewolfPrompter.SeatName(next.Actor!.Value), StringComparison.Ordinal))).Count();
        var present = events.First(e => e.Type == WerewolfEvents.DiscussionStarted && e.Data!["participants"].Split(',').Length > 0)
            .Data!["participants"].Split(',').Select(int.Parse);
        debates.Add((count, speeches.Count, answered, present.Count(p => speeches.All(s => s.Actor != p))));
    }
}

IAgent CreateAgent(int seat, ulong gameSeed)
{
    var spec = seat < seatSpecs.Count ? seatSpecs[seat] : "random";
    if (spec.Equals("random", StringComparison.OrdinalIgnoreCase))
        return new RandomAgent(DeterministicRandom.Derive(gameSeed, (ulong)seat + 1), $"Sim-{seat}");

    if (spec.Equals("fake", StringComparison.OrdinalIgnoreCase))
        return new FakePlayer(DeterministicRandom.Derive(gameSeed, (ulong)seat + 1), $"Faux-{seat}");

    var personality = personalities.Count == 0 ? "neutral" : personalities[Math.Min(seat, personalities.Count - 1)];
    return new LlmAgent(factory.Create(spec), prompter, new AgentProfile(language, personality, memory));
}

void PrintUsage(MatchRecord record)
{
    if (record.TotalUsage.Calls == 0)
        return;
    Console.WriteLine();
    Console.WriteLine("Seat       Modèle                              Appels   Entrée  Cache lu  Sortie   Coût");
    for (var seat = 0; seat < record.Seats.Count; seat++)
    {
        var usage = record.UsageOf(seat);
        if (usage.Calls == 0) continue;
        Console.WriteLine($"{WerewolfPrompter.SeatName(seat),-10} {record.Seats[seat].Model,-35} {usage.Calls,6} {usage.InputTokens,8} {usage.CacheReadTokens,9} {usage.OutputTokens,7}   {FormatCost(usage)}");
    }
    Console.WriteLine($"Total : {FormatCost(record.TotalUsage)}");
}

static string FormatCost(ModelUsage usage) =>
    usage.IsPriced ? $"{usage.CostUsd:0.0000} $" : $"≥ {usage.CostUsd:0.0000} $ ({usage.UnpricedCalls} appels sans prix configuré)";

int Int(string key, int fallback) =>
    options.TryGetValue(key, out var value) ? int.Parse(value, CultureInfo.InvariantCulture) : fallback;

List<string> List(string key) =>
    options.TryGetValue(key, out var value) ? value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList() : [];

static Dictionary<string, string> ParseArgs(string[] args)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--"))
            throw new ArgumentException($"Unexpected argument '{args[i]}'. Options look like --players 8.");
        result[args[i][2..]] = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
    }
    return result;
}

static string Describe(GameEvent e)
{
    static string Name(int? seat) => seat is { } s ? WerewolfPrompter.SeatName(s) : "";
    var who = Name(e.Actor);
    var target = Name(e.Target);
    var data = e.Data is null ? "" : " " + string.Join(' ', e.Data.Select(kv => $"{kv.Key}={kv.Value}"));
    var scope = e.Visibility switch
    {
        EventVisibility.Public => "",
        EventVisibility.Restricted => $" [privé: {string.Join(',', e.Audience.Select(p => Name(p)))}]",
        _ => " [caché]",
    };
    var line = e.Type switch
    {
        WerewolfEvents.NightStarted => $"=== Nuit {e.Round} ===",
        WerewolfEvents.DayStarted => $"=== Jour {e.Round} ===",
        WerewolfEvents.Speech or WerewolfEvents.WolfMessage => $"{who} : « {e.Text} »",
        WerewolfEvents.PlayerReady => $"{who} est prêt",
        WerewolfEvents.PlayerUnready => $"{who} n'est plus prêt",
        WerewolfEvents.MessageInterrupted => $"{who} n'a pas fini d'écrire : « {e.Text} »",
        WerewolfEvents.DiscussionStarted => $"-- discussion ouverte ({e.Data?["durationSeconds"]} s max)",
        WerewolfEvents.DiscussionEnded => $"-- discussion close : {e.Data?["reason"]} après {e.Data?["elapsedSeconds"]} s",
        WerewolfEvents.VoteCast or WerewolfEvents.WolfVote => $"{who} vote contre {target}",
        _ => $"{e.Type} {who} {target}{data}".TrimEnd(),
    };
    var time = TimeSpan.FromMilliseconds(e.TimeMs);
    return $"[{(int)time.TotalMinutes:00}:{time.Seconds:00}.{time.Milliseconds / 100}] {line}{scope}";
}
