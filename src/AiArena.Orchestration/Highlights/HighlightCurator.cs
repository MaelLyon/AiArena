using System.Text;
using System.Text.Json;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Orchestration.Persistence;
using AiArena.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Highlights;

public sealed class CuratorSettings
{
    public const string Section = "Curator";

    /// <summary>The model that picks the highlights ("provider:model"); empty: rules pick them.</summary>
    public string? Model { get; set; } = "anthropic:claude-haiku-5-5";

    /// <summary>Moments picked per match, best first.</summary>
    public int Moments { get; set; } = 3;

    /// <summary>Matches played this recently are picked from; older ones keep the rules.</summary>
    public TimeSpan Within { get; set; } = TimeSpan.FromDays(3);

    /// <summary>No call while less than this remains of the day's or the month's budget.</summary>
    public decimal MinBudgetUsd { get; set; } = 0.10m;

    public TimeSpan Every { get; set; } = TimeSpan.FromMinutes(2);
}

/// <summary>A moment a model picked: the event it is (by sequence), a title, a caption to post.</summary>
public sealed record CuratedMoment(int Sequence, string Title, string Caption, string? Why = null);

/// <summary>
/// Picks the moments of each match worth a clip or a short with a small model: it reads the
/// whole match as numbered lines (what everyone said and did, roles included, as the stream
/// shows it) and answers the best moments, each with a title and a caption in the channel's
/// language. Only numbers of real lines are kept. One call per match, once it is played,
/// counted in the arena's budget; a failed call is kept too (no retry) and the rules pick.
/// </summary>
public sealed class HighlightCurator(
    IDbContextFactory<ArenaDbContext> contexts,
    MatchStore store,
    GameModuleCatalog games,
    ChatModelFactory models,
    BudgetGuard budget,
    CuratorSettings settings,
    ArenaSettings arena,
    TimeProvider time,
    ILogger<HighlightCurator> logger,
    Func<string, IChatModel>? createModel = null) : BackgroundService
{
    public const int MaxTitle = 70;
    public const int MaxCaption = 220;
    private const int MaxText = 240;
    private static readonly HashSet<string> Noise = new(StringComparer.Ordinal) { "player_ready", "player_unready", "message_interrupted" };

    public const string Schema = """
        {
          "type": "object",
          "properties": {
            "moments": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "line": { "type": "integer", "description": "The number of the line the moment is, as written in the transcript." },
                  "title": { "type": "string", "description": "A short hook, shown big on the video." },
                  "caption": { "type": "string", "description": "One or two sentences to post with the video." },
                  "why": { "type": "string", "description": "Why it makes a good short, in a few words." }
                },
                "required": ["line", "title", "caption", "why"],
                "additionalProperties": false
              }
            }
          },
          "required": ["moments"],
          "additionalProperties": false
        }
        """;

    /// <summary>The moments picked for these matches; a match without a usable pick is left out.</summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CuratedMoment>>> MomentsAsync(IEnumerable<Guid> matches, CancellationToken ct = default)
    {
        var ids = matches.ToList();
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var rows = await db.Curations.AsNoTracking().Where(c => ids.Contains(c.MatchId)).ToListAsync(ct);
        return rows.Select(r => (r.MatchId, Moments: Read(r.Json))).Where(r => r.Moments.Count > 0)
            .ToDictionary(r => r.MatchId, r => r.Moments);
    }

    public static IReadOnlyList<CuratedMoment> Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<CuratedMoment>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(settings.Model))
            return;
        var provider = settings.Model.Split(':')[0];
        if (!ChatModelFactory.HasKey(provider))
        {
            logger.LogWarning("Highlights picked by rules: no API key for {Provider} ({Model}).", provider, settings.Model);
            return;
        }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Several matches waiting: one after the other, then a pause.
                while (await CurateNextAsync(stoppingToken))
                {
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Highlight picking failed.");
            }
            await Task.Delay(settings.Every, time, stoppingToken);
        }
    }

    /// <summary>Picks the moments of the newest played match without a pick. False when there is none, or no budget.</summary>
    public async Task<bool> CurateNextAsync(CancellationToken ct)
    {
        if ((await budget.GetStatusAsync(ct)).Remaining < settings.MinBudgetUsd)
            return false;
        var since = time.GetUtcNow().UtcDateTime - settings.Within;
        MatchEntity? match;
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            var done = db.Curations.Select(c => c.MatchId);
            var candidates = await db.Matches.AsNoTracking().Include(m => m.Seats)
                .Where(m => m.Status == MatchStatus.Completed && m.EndedAt >= since && !done.Contains(m.Id))
                .OrderByDescending(m => m.Number).Take(10).ToListAsync(ct);
            match = candidates.FirstOrDefault(store.IsVisible);
        }
        if (match is null || games.Find(match.GameType) is not { } module || await store.LoadRecordAsync(match.Id, ct) is not { } record)
            return false;

        var entity = new MatchCurationEntity { MatchId = match.Id, Model = settings.Model!, CreatedAt = time.GetUtcNow().UtcDateTime };
        try
        {
            var language = arena.EffectiveLanguages[0];
            var (transcript, sequences) = Transcript(record, module, match);
            var response = await (createModel ?? models.Create)(settings.Model!).CompleteAsync(
                new ChatRequest(Instructions(module.Definition.DisplayName, language, settings.Moments), [transcript],
                    "Pick the moments now. Answer the JSON object only.", 1500, Schema), ct);
            entity.CostUsd = response.Usage.CostUsd;
            var moments = Parse(response.Text, sequences, settings.Moments);
            entity.Json = JsonSerializer.Serialize(moments);
            if (moments.Count == 0)
                entity.Error = "No usable moment in the answer.";
            logger.LogInformation("Match #{Number}: {Count} moment(s) picked by {Model} ({Cost:0.0000} USD).",
                match.Number, moments.Count, settings.Model, entity.CostUsd);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            entity.Error = ex.Message.Length <= 500 ? ex.Message : ex.Message[..500];
            logger.LogWarning(ex, "Moments of match #{Number} not picked: the rules pick them.", match.Number);
        }
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            db.Curations.Add(entity);
            await db.SaveChangesAsync(ct);
        }
        return true;
    }

    public static string Instructions(string game, string language, int moments) => $"""
        You edit the highlights of "{game}" matches played by AI models (each player is an AI; its
        model is given). Viewers watch on Twitch with every secret shown: roles, night actions,
        private chats and the players' thoughts.

        Pick the {moments} best moments of this match for 30-second vertical videos (YouTube
        Shorts, TikTok), best first. A good moment has a payoff seen on screen right at its line:
        a death or a vote that lands, a lie exposed, a player caught by their own words, a wrong
        accusation that kills an innocent, a desperate defence, a funny or striking line, a
        reversal. Prefer moments a newcomer understands in 20 seconds. Never two moments that
        are the same event.

        For each: "line", the number of the line where the moment lands (the death, the vote
        result, the line itself; it must be a number written in the transcript); "title", a hook
        of at most 60 characters, without spoiling the moment before it plays, written in the
        language "{language}"; "caption", one or two sentences to post with it, in the same
        language, at most 200 characters; "why", a few words.
        """;

    /// <summary>The match as numbered lines (by event sequence), roles first: what the stream shows.</summary>
    public static (string Text, IReadOnlySet<int> Sequences) Transcript(MatchRecord record, IGameModule module, MatchEntity match)
    {
        var text = new StringBuilder();
        var seats = match.Seats.OrderBy(s => s.Seat).ToList();
        text.AppendLine($"Match #{match.Number}, {seats.Count} players. Result: {record.Result.Outcome} ({record.Result.Reason}).");
        text.AppendLine("Players:");
        foreach (var seat in seats)
            text.AppendLine($"- {module.SeatName(seat.Seat)}: {seat.Role ?? "?"}, played by {seat.Model}");
        text.AppendLine();
        text.AppendLine("Transcript (line number, phase and round, event, who, to whom, details):");
        var sequences = new HashSet<int>();
        string Name(int? seat) => seat is { } s ? module.SeatName(s) : "";
        foreach (var e in record.Events)
        {
            if (Noise.Contains(e.Type))
                continue;
            sequences.Add(e.Sequence);
            text.Append($"{e.Sequence} [{e.Phase} {e.Round}] {e.Type}");
            if (e.Actor is not null)
                text.Append($" by {Name(e.Actor)}");
            if (e.Target is not null)
                text.Append($" -> {Name(e.Target)}");
            if (e.Data is { Count: > 0 } data)
                text.Append(' ').Append(string.Join(", ", data.Where(d => d.Key != "roles").Select(d => $"{d.Key}={d.Value}")));
            if (e.Visibility != EventVisibility.Public)
                text.Append(" (secret)");
            if (!string.IsNullOrWhiteSpace(e.Text))
            {
                var said = e.Text.ReplaceLineEndings(" ");
                text.Append($": \"{(said.Length <= MaxText ? said : said[..MaxText] + "…")}\"");
            }
            text.AppendLine();
        }
        return (text.ToString(), sequences);
    }

    /// <summary>The moments of an answer that name real lines, once each, cut to their limits.</summary>
    public static IReadOnlyList<CuratedMoment> Parse(string answer, IReadOnlySet<int> sequences, int max)
    {
        var start = answer.IndexOf('{');
        var end = answer.LastIndexOf('}');
        if (start < 0 || end <= start)
            return [];
        try
        {
            using var document = JsonDocument.Parse(answer[start..(end + 1)]);
            if (!document.RootElement.TryGetProperty("moments", out var list) || list.ValueKind != JsonValueKind.Array)
                return [];
            var moments = new List<CuratedMoment>();
            foreach (var item in list.EnumerateArray())
            {
                if (!item.TryGetProperty("line", out var line) || !line.TryGetInt32(out var sequence) || !sequences.Contains(sequence)
                    || moments.Any(m => m.Sequence == sequence))
                    continue;
                var title = Text(item, "title", MaxTitle);
                if (title.Length == 0)
                    continue;
                moments.Add(new CuratedMoment(sequence, title, Text(item, "caption", MaxCaption), Text(item, "why", 200)));
                if (moments.Count == max)
                    break;
            }
            return moments;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string Text(JsonElement item, string name, int max)
    {
        var text = item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }
}
