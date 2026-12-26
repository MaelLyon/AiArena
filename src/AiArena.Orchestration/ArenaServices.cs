using Microsoft.Extensions.DependencyInjection.Extensions;
using AiArena.Games;
using AiArena.Orchestration.Persistence;
using AiArena.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AiArena.Orchestration;

public static class ArenaServices
{
    /// <summary>
    /// Registers the arena: database, models, lineup generator, budget and the orchestrator
    /// as a hosted service.
    /// </summary>
    /// <param name="provider">"sqlite" (default) or "postgres".</param>
    public static IServiceCollection AddArena(
        this IServiceCollection services, ArenaSettings settings, string provider, string connectionString, PricingCatalog pricing,
        bool hostOrchestrator = true, ArenaVersion? version = null)
    {
        settings.Validate();
        version ??= ArenaVersion.Dev;
        services.AddSingleton(version);
        services.AddDbContextFactory<ArenaDbContext>(options => UseDatabase(options, provider, connectionString));
        services.AddSingleton(settings);
        services.AddSingleton(pricing);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(GameCatalog.Modules);
        services.AddSingleton(GameCatalog.Modules.CreateRegistry());
        services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromMinutes(5) });
        services.AddSingleton(sp => new ChatModelFactory(sp.GetRequiredService<HttpClient>(), pricing));
        services.AddSingleton<IAgentFactory, AgentFactory>();
        services.AddSingleton<LineupGenerator>();
        services.AddSingleton(sp => new MatchStore(sp.GetRequiredService<IDbContextFactory<ArenaDbContext>>())
        {
            HideSimulated = settings.HideSimulatedMatches,
            Version = version.Id,
        });
        services.AddSingleton<BudgetGuard>();
        services.AddSingleton<RosterService>();
        services.AddSingleton<BudgetLimitsService>();
        services.AddSingleton<StreamSoundService>();
        services.AddSingleton<IModelProbe, ModelProbe>();
        services.AddSingleton(sp => new ModelLister(sp.GetRequiredService<HttpClient>(), pricing));
        services.AddSingleton<ArenaMetrics>();
        services.AddSingleton<ViewerWishes>();
        if (!string.IsNullOrWhiteSpace(settings.Veilleur.Url))
            services.AddSingleton<AiArena.Core.Games.IFloorArbiter>(sp =>
                new VeilleurArbiter(sp.GetRequiredService<HttpClient>(), new Uri(settings.Veilleur.Url), settings.Veilleur.Token, settings.Veilleur.Source));
        services.AddSingleton<ArenaOrchestrator>();
        services.AddSingleton<Evals.EvalService>();
        services.AddSingleton<Evals.EvalScheduler>();
        services.AddSingleton<Reports.ReportService>();
        services.AddSingleton<Reports.ReportScheduler>();
        services.TryAddSingleton(new Monitoring.MonitorSettings());
        services.AddSingleton<Monitoring.ArenaMonitor>();
        services.AddSingleton<Monitoring.MonitorScheduler>();
        if (hostOrchestrator)
        {
            services.AddHostedService(sp => sp.GetRequiredService<ArenaOrchestrator>());
            services.AddHostedService(sp => sp.GetRequiredService<Evals.EvalScheduler>());
            services.AddHostedService(sp => sp.GetRequiredService<Reports.ReportScheduler>());
            services.AddHostedService(sp => sp.GetRequiredService<Monitoring.MonitorScheduler>());
        }
        return services;
    }

    /// <summary>Registers the channel that broadcasts saved matches; the publisher is up to the host.</summary>
    public static IServiceCollection AddChannel<TPublisher>(this IServiceCollection services, Broadcast.BroadcastSettings settings)
        where TPublisher : class, Broadcast.IChannelPublisher
    {
        services.AddSingleton(settings);
        services.AddSingleton<Broadcast.ChannelState>();
        services.AddSingleton<Broadcast.IChannelPublisher, TPublisher>();
        services.AddSingleton<Broadcast.ChannelBroadcaster>();
        services.AddHostedService(sp => sp.GetRequiredService<Broadcast.ChannelBroadcaster>());
        return services;
    }

    /// <summary>
    /// Registers the bets of the channel on Twitch. They only open once Betting:Enabled is
    /// true and the Twitch credentials are set.
    /// </summary>
    public static IServiceCollection AddBetting(this IServiceCollection services, Betting.BettingSettings settings, Betting.TwitchSettings twitch)
    {
        services.AddSingleton(settings);
        services.AddSingleton(twitch);
        services.AddSingleton<Betting.TwitchConnection>();
        services.AddSingleton<Twitch.TwitchApi>();
        services.AddSingleton<Betting.IBettingPlatform, Betting.TwitchBettingPlatform>();
        services.AddSingleton<Betting.BettorBoard>();
        services.AddSingleton<Betting.BettingService>();
        services.AddSingleton<Broadcast.IChannelObserver>(sp => sp.GetRequiredService<Betting.BettingService>());
        services.AddSingleton<Twitch.StreamTitle>();
        services.AddSingleton<Broadcast.IChannelObserver>(sp => sp.GetRequiredService<Twitch.StreamTitle>());
        services.AddSingleton<Twitch.ChatCommands>();
        services.AddSingleton<Twitch.ITwitchEventHandler>(sp => sp.GetRequiredService<Twitch.ChatCommands>());
        // Configured by the host (LiveSlots section) when it registers its own settings.
        services.TryAddSingleton(new LiveSlotSettings());
        services.AddSingleton<LiveSlots>();
        // Configured by the host (Curator section); its background loop runs where matches are played.
        services.TryAddSingleton(new Highlights.CuratorSettings());
        services.AddSingleton<Highlights.HighlightCurator>();
        services.AddSingleton<Twitch.TwitchSchedule>();
        services.AddSingleton<Twitch.DiscordAlerts>();
        services.AddSingleton<Broadcast.IChannelObserver>(sp => sp.GetRequiredService<Twitch.DiscordAlerts>());
        services.AddSingleton<Twitch.TwitchClips>();
        services.AddSingleton<Broadcast.IChannelObserver>(sp => sp.GetRequiredService<Twitch.TwitchClips>());
        services.AddSingleton<Twitch.TwitchFollowers>();
        services.AddSingleton<Twitch.ITwitchEventHandler>(sp => sp.GetRequiredService<Twitch.TwitchFollowers>());
        services.AddSingleton<Twitch.TwitchRewards>();
        services.AddSingleton<Twitch.ITwitchEventHandler>(sp => sp.GetRequiredService<Twitch.TwitchRewards>());
        services.AddSingleton<Twitch.TwitchEventSub>();
        services.AddHostedService(sp => sp.GetRequiredService<Twitch.TwitchEventSub>());
        return services;
    }

    public static DbContextOptionsBuilder UseDatabase(DbContextOptionsBuilder options, string provider, string connectionString) =>
        provider.ToLowerInvariant() switch
        {
            "sqlite" => options.UseSqlite(connectionString),
            "postgres" or "postgresql" => options.UseNpgsql(connectionString),
            _ => throw new InvalidOperationException($"Unknown database provider '{provider}': use sqlite or postgres."),
        };
}
