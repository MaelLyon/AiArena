using AiArena.Orchestration;
using AiArena.Orchestration.Persistence;
using AiArena.Providers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Runs the arena: matches are planned, played, saved and resumed after a crash, without
// human intervention, within the configured budget. Settings come from appsettings.json,
// environment variables (Arena__Budget__MonthlyUsd=10) or the command line (--Arena:Seed 42).
//
//   run      (default) play matches until stopped with Ctrl+C
//   status   budget, queue, recent results and win rates, then exit

var command = args.Length > 0 && !args[0].StartsWith('-') ? args[0].ToLowerInvariant() : "run";
var hostArgs = command == "run" && args.Length > 0 && !args[0].StartsWith('-') ? args[1..] : args.SkipWhile(a => !a.StartsWith('-')).ToArray();

// Settings are read next to the program; the SQLite file is created in the current folder.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = hostArgs, ContentRootPath = AppContext.BaseDirectory });
var settings = builder.Configuration.GetSection(ArenaSettings.Section).Get<ArenaSettings>() ?? new ArenaSettings();
var pricing = PricingCatalog.CreateDefault();
if (builder.Configuration["Arena:PricingFile"] is { Length: > 0 } pricingFile)
    pricing.LoadOverrides(pricingFile);

builder.Services.AddArena(
    settings,
    builder.Configuration["Database:Provider"] ?? "sqlite",
    builder.Configuration.GetConnectionString("Arena") ?? "Data Source=arena.db",
    pricing);
using var host = builder.Build();

switch (command)
{
    case "run":
        RosterValidator.Validate(settings, pricing, host.Services.GetRequiredService<ChatModelFactory>());
        await host.RunAsync();
        return 0;
    case "status":
        await PrintStatusAsync(host.Services);
        return 0;
    default:
        Console.Error.WriteLine($"Unknown command '{command}'. Commands: run, status.");
        return 1;
}

static async Task PrintStatusAsync(IServiceProvider services)
{
    var store = services.GetRequiredService<MatchStore>();
    await store.EnsureCreatedAsync();
    var budget = await services.GetRequiredService<BudgetGuard>().GetStatusAsync();

    Console.WriteLine($"Budget : {budget.MonthSpent:0.0000} / {budget.MonthLimit:0.00} USD ce mois"
        + (budget.DayLimit is { } day ? $", {budget.DaySpent:0.0000} / {day:0.00} USD aujourd'hui" : "")
        + $", plafond par partie {budget.MaxPerMatch:0.00} USD");
    foreach (var status in Enum.GetValues<MatchStatus>())
        Console.Write($"{status}: {await store.CountAsync(status)}  ");
    Console.WriteLine();

    Console.WriteLine("\nProchaines parties :");
    foreach (var match in await store.ListAsync(MatchStatus.Scheduled, 5, newestFirst: false))
        Console.WriteLine($"  #{match.Number} {(match.Ranked ? "classée" : "libre ")} {match.Seats.Count} joueurs : "
            + string.Join(", ", match.Seats.GroupBy(s => s.Model).Select(g => $"{g.Count()}× {g.Key}")));

    Console.WriteLine("\nDernières parties :");
    foreach (var match in await store.ListAsync(MatchStatus.Completed, 10, newestFirst: true))
        Console.WriteLine($"  #{match.Number} {match.EndedAt:yyyy-MM-dd HH:mm} {match.Outcome,-11} {match.ActionCount,5} décisions "
            + $"{match.CostUsd,9:0.0000} USD{(match.UnpricedCalls > 0 ? " (+ appels sans prix)" : "")}{(match.ReplayVerified ? "" : " REPLAY NON VÉRIFIÉ")}");

    foreach (var ranked in new bool?[] { true, null })
    {
        Console.WriteLine(ranked == true ? "\nTaux de victoire, parties classées :" : "\nTaux de victoire, toutes parties :");
        foreach (var stats in await store.ModelStatsAsync(new StatsFilter(Ranked: ranked)))
            Console.WriteLine($"  {stats.Model,-40} {stats.Wins,5}/{stats.Games,-5} {stats.WinRate,6:P1}  {stats.CostUsd,9:0.0000} USD  {stats.Fallbacks} replis");
    }

    Console.WriteLine("\nPar rôle, toutes parties :");
    foreach (var stats in await store.ModelRoleStatsAsync())
        Console.WriteLine($"  {stats.Model,-40} {stats.Role,-10} {stats.Wins,5}/{stats.Games,-5} {stats.WinRate,6:P1}");
}
