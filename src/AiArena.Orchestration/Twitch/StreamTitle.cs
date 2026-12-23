using System.Text.Json.Nodes;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Twitch;

/// <summary>
/// Keeps the stream's title on the match on air ("Des IA jouent au Loup-garou 24h/24 · Partie #42 ·
/// Pariez vos points !"), so the channel reads as live and new in Twitch's directory. The built-in
/// title leaves the AIs' names out, which made it too long; a custom one may name them with {models}. Needs the right channel:manage:broadcast.
/// </summary>
public sealed class StreamTitle(TwitchApi api, TwitchSettings settings, ArenaSettings arena, ILogger<StreamTitle> logger) : IChannelObserver
{
    public const int MaxLength = 140;
    private string? _last;

    public async Task OnAirAsync(MatchOnAir match, CancellationToken ct)
    {
        if (!settings.AutoTitle || !api.IsConnected || !api.Grants(TwitchConnection.BroadcastScope))
            return;
        var title = Compose(settings.Title, match, arena.EffectiveLanguages[0]);
        if (title == _last)
            return;
        try
        {
            var broadcaster = await api.BroadcasterIdAsync(ct);
            await api.SendAsync(HttpMethod.Patch, $"/channels?broadcaster_id={broadcaster}", new JsonObject { ["title"] = title }, ct);
            _last = title;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Stream title not changed.");
        }
    }

    public Task OffAirAsync(MatchOnAir match, string? outcome, CancellationToken ct) => Task.CompletedTask;

    /// <summary>The title of a match: the template's, or the built-in one in this language.</summary>
    public static string Compose(string? template, MatchOnAir match, string language)
    {
        var fr = language.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
        var models = Models(match.Models ?? [], fr);
        var replay = match.IsReplay ? fr ? " · Rediffusion" : " · Rerun" : "";
        var title = string.IsNullOrWhiteSpace(template)
            ? fr
                ? $"Des IA jouent au Loup-garou 24h/24 · Partie #{match.Number}{replay} · Pariez vos points !"
                : $"AIs play Werewolf 24/7 · Game #{match.Number}{replay} · Bet your points!"
            : template.Replace("{match}", match.Number.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Replace("{replay}", replay);
        // The models, when the template names them, fill what is left.
        var room = MaxLength - (title.Length - "{models}".Length);
        var list = "";
        foreach (var model in models)
        {
            var next = list.Length == 0 ? model : $"{list}, {model}";
            if (next.Length > room)
                break;
            list = next;
        }
        title = title.Replace("{models}", list);
        return title.Length <= MaxLength ? title : title[..(MaxLength - 1)] + "…";
    }

    /// <summary>Each model once, by its short name: "anthropic:claude-x@high" reads "claude-x".</summary>
    public static IReadOnlyList<string> Models(IEnumerable<string> models, bool fr) => models
        .Select(m => m == "random" ? fr ? "IA simulées" : "simulated AIs" : m[(m.IndexOf(':') + 1)..].Split('@')[0])
        .Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
