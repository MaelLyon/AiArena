using System.Text;
using System.Text.Json;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Orchestration.Broadcast;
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

/// <summary>
/// A moment a model picked: the event it lands on (by sequence), a title, a caption to post,
/// and for a short made by hand, the lines of its scene (transcript labels: an event's
/// sequence, or "D" and a decision's index for a player's thought) and a sentence of context.
/// </summary>
public sealed record CuratedMoment(int Sequence, string Title, string Caption, string? Why = null,
    IReadOnlyList<string>? Lines = null, string? Setup = null);

/// <summary>One line of a short's scene, as the match recorded it: nothing rewritten.</summary>
/// <param name="Kind">The event's type ("speech", "vote_cast"...), or "thought" for a player's private reasoning.</param>
/// <param name="Secret">Not seen by every player: a night action, the wolves' chat, a thought.</param>
public sealed record ScriptLine(string Label, string Phase, int Round, string Kind, string? Speaker, string? Role, string? Model,
    string? Target, string? TargetRole, string? Text, bool Secret);

/// <summary>A short to make by hand: the moment, its scene line by line, the text to post.</summary>
/// <param name="Rank">1 for the best moment of its match.</param>
/// <param name="Day">Everything seen on screen in the moment's phase up to it (thoughts aside): to pick more lines from.</param>
public sealed record ShortScript(Guid MatchId, long Number, int Rank, string Title, string? Setup, string Caption, string Language,
    DateTime? PlayedAt, IReadOnlyList<ScriptLine> Lines, string Moment, IReadOnlyList<ScriptLine> Day);

/// <summary>
/// Picks the moments of each match worth a clip or a short with a small model: it reads the
/// whole match as labelled lines (what everyone said and did, and thought, roles included, as
/// the stream shows it) and answers the best moments, each with a title, a caption in the
/// channel's language, a sentence of context and the lines of its scene. Only labels of real
/// lines are kept, and scripts quote the record word for word. One call per match, once it is
/// played, counted in the arena's budget; a failed call is kept too (no retry) and the rules pick.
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
    public const int MaxSetup = 300;
    public const int MaxLines = 16;
    /// <summary>A scene shows at least this many lines everyone saw (messages, votes): thoughts alone are too abstract.</summary>
    public const int MinPublicLines = 4;
    private const int MaxDay = 80;
    private const int MaxText = 240;
    private const int FallbackLines = 6;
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
                  "line": { "type": "integer", "description": "The number of the event line the moment lands on, as written in the transcript." },
                  "lines": { "type": "array", "items": { "type": "string" }, "description": "Labels of the lines of its scene, in order, ending with the moment." },
                  "setup": { "type": "string", "description": "One sentence a newcomer needs before the scene." },
                  "title": { "type": "string", "description": "A short hook, shown big on the video." },
                  "caption": { "type": "string", "description": "One or two sentences to post with the video." },
                  "why": { "type": "string", "description": "Why it makes a good short, in a few words." }
                },
                "required": ["line", "lines", "setup", "title", "caption", "why"],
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

    /// <summary>The scripts of the matches played in the last <paramref name="days"/> days, newest first, best moment first.</summary>
    public async Task<IReadOnlyList<ShortScript>> ScriptsAsync(int days, CancellationToken ct = default)
    {
        var since = time.GetUtcNow().UtcDateTime.AddDays(-days);
        await store.EnsureCreatedAsync(ct);
        List<(MatchCurationEntity Curation, MatchEntity Match)> picked;
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            picked = (await db.Curations.AsNoTracking()
                    .Join(db.Matches.AsNoTracking().Include(m => m.Seats), c => c.MatchId, m => m.Id, (c, m) => new { c, m })
                    .Where(x => x.m.EndedAt >= since).OrderByDescending(x => x.m.Number).Take(30).ToListAsync(ct))
                .Select(x => (x.c, x.m)).ToList();
        }
        var scripts = new List<ShortScript>();
        foreach (var (curation, match) in picked)
        {
            var moments = Read(curation.Json);
            if (moments.Count == 0 || games.Find(match.GameType) is not { } module || await store.LoadRecordAsync(match.Id, ct) is not { } record)
                continue;
            var lines = Lines(record, module, match);
            for (var i = 0; i < moments.Count; i++)
                if (Script(match, moments[i], i + 1, lines) is { } script)
                    scripts.Add(script);
        }
        return scripts;
    }

    /// <summary>Forgets the pick of a match: the model reads it again at its next round (within <see cref="CuratorSettings.Within"/>).</summary>
    public async Task<bool> ForgetAsync(Guid matchId, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Curations.Where(c => c.MatchId == matchId).ExecuteDeleteAsync(ct) > 0;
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
            var (transcript, events, labels) = Transcript(record, module, match);
            var response = await (createModel ?? models.Create)(settings.Model!).CompleteAsync(
                new ChatRequest(Instructions(module.Definition.DisplayName, language, settings.Moments), [transcript],
                    "Pick the moments now. Answer the JSON object only.", 3000, Schema), ct);
            entity.CostUsd = response.Usage.CostUsd;
            var moments = Parse(response.Text, events, labels, settings.Moments);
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
        private chats and the players' thoughts (lines labelled D...).

        Pick the {moments} best moments of this match for 30-second vertical videos (YouTube
        Shorts, TikTok), best first. A good moment has a payoff right at its line: a death or a
        vote that lands, a lie exposed, a player caught by their own words, a wrong accusation
        that kills an innocent, a desperate defence, a funny or striking line, a reversal. The
        contrast between what a player says and what they privately think is gold. Prefer
        moments a newcomer understands in 20 seconds. Never two moments that are the same event.

        For each:
        - "line": the number of the event line where the moment lands (a death, a vote result,
          a message...); it must be a number written in the transcript, not a D label.
        - "lines": the labels of the 8 to 15 lines that tell its scene, in order, ending with
          "line". A viewer who knows nothing must follow what happened from these lines alone:
          first what the players said in public that the moment hangs on (a claim, an
          accusation, a lie, a defence), then the votes or actions that lead to it, then the
          moment. Add at most 3 thoughts (D labels), only where the contrast with what was said
          is the point (the wolf thinking the opposite of what they claim). Never a scene of
          thoughts alone. Labels as written: "123" for an event, "D45" for a thought.
        - "setup": one or two sentences giving a newcomer what the scene needs (who is secretly
          what, what is at stake), in the language "{language}", at most 250 characters.
        - "title": a hook of at most 60 characters, in the same language, that never gives the
          payoff away (no winner, no who dies).
        - "caption": one or two sentences to post with it, in the same language, at most 200
          characters.
        - "why": a few words.
        """;

    /// <summary>
    /// The match as labelled lines, in the order the stream shows them, roles first: events by
    /// their sequence, players' thoughts by "D" and their decision's index.
    /// </summary>
    public static (string Text, IReadOnlySet<int> Events, IReadOnlySet<string> Labels) Transcript(MatchRecord record, IGameModule module, MatchEntity match)
    {
        var text = new StringBuilder();
        var seats = match.Seats.OrderBy(s => s.Seat).ToList();
        text.AppendLine($"Match #{match.Number}, {seats.Count} players. Result: {record.Result.Outcome} ({record.Result.Reason}).");
        text.AppendLine("Players:");
        foreach (var seat in seats)
            text.AppendLine($"- {module.SeatName(seat.Seat)}: {seat.Role ?? "?"}, played by {seat.Model}");
        text.AppendLine();
        text.AppendLine("Transcript (label, phase and round, what happened, who, to whom, details):");
        var events = new HashSet<int>();
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Lines(record, module, match).Values)
        {
            labels.Add(line.Label);
            if (line.Kind != "thought")
                events.Add(int.Parse(line.Label, System.Globalization.CultureInfo.InvariantCulture));
            text.Append($"{line.Label} [{line.Phase} {line.Round}] {line.Kind}");
            if (line.Speaker is not null)
                text.Append($" by {line.Speaker}");
            if (line.Target is not null)
                text.Append($" -> {line.Target}");
            if (line.Secret)
                text.Append(" (secret)");
            if (line.Text is { Length: > 0 } said)
                text.Append($": \"{(said.Length <= MaxText ? said : said[..MaxText] + "…")}\"");
            text.AppendLine();
        }
        return (text.ToString(), events, labels);
    }

    /// <summary>Every line of the match a script may quote, by label, in the stream's order.</summary>
    public static IReadOnlyDictionary<string, ScriptLine> Lines(MatchRecord record, IGameModule module, MatchEntity match)
    {
        var seats = match.Seats.ToDictionary(s => s.Seat);
        string? Name(int? seat) => seat is { } s ? module.SeatName(s) : null;
        string? Role(int? seat) => seat is { } s && seats.TryGetValue(s, out var found) ? found.Role : null;
        string? Model(int? seat) => seat is { } s && seats.TryGetValue(s, out var found) ? found.Model : null;
        // Decisions sit right after the events their player had seen: the stream's order.
        var timeline = TimelineBuilder.Build(match, record, module.Definition);
        var lines = new Dictionary<string, ScriptLine>(StringComparer.Ordinal);
        string phase = "", round = "0";
        foreach (var item in timeline.Items)
        {
            if (item.Event is { } e)
            {
                (phase, round) = (e.Phase, e.Round.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (Noise.Contains(e.Type))
                    continue;
                var details = e.Data is { Count: > 0 } data
                    ? string.Join(", ", data.Where(d => d.Key is not "roles" and not "participants").Select(d => $"{d.Key}={d.Value}"))
                    : null;
                var said = e.Text?.ReplaceLineEndings(" ");
                var label = e.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
                lines[label] = new ScriptLine(label, e.Phase, e.Round, e.Type, Name(e.Actor), Role(e.Actor), Model(e.Actor), Name(e.Target),
                    Role(e.Target), said is { Length: > 0 } ? said : details is { Length: > 0 } ? details : null, e.Visibility != EventVisibility.Public);
            }
            else if (item.Decision is { Thought: { Length: > 0 } thought } d)
            {
                var label = $"D{d.Index}";
                lines[label] = new ScriptLine(label, phase, int.Parse(round, System.Globalization.CultureInfo.InvariantCulture), "thought",
                    Name(d.Actor), Role(d.Actor), Model(d.Actor), Name(d.Target), Role(d.Target), thought.ReplaceLineEndings(" "), true);
            }
        }
        return lines;
    }

    /// <summary>
    /// A moment's script: its scene as the model listed it, else the last few messages and
    /// votes before it. Null when its line is not in the match.
    /// </summary>
    public static ShortScript? Script(MatchEntity match, CuratedMoment moment, int rank, IReadOnlyDictionary<string, ScriptLine> lines)
    {
        var at = moment.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!lines.ContainsKey(at))
            return null;
        var order = lines.Keys.ToList();
        var position = order.Select((label, index) => (label, index)).ToDictionary(p => p.label, p => p.index);
        var landing = lines[at];
        // The moment's phase up to it, as the screen showed it: what the scene is cut from.
        var day = order.Take(position[at] + 1)
            .Where(l => lines[l].Phase == landing.Phase && lines[l].Round == landing.Round && lines[l].Kind is not "thought")
            .TakeLast(MaxDay).ToList();
        static bool Public(ScriptLine l) => !l.Secret && l.Kind is not "thought" and not "discussion_started" and not "discussion_ended";

        var scene = (moment.Lines ?? []).Where(lines.ContainsKey).Distinct().ToHashSet();
        // Too few lines everyone saw (a scene of thoughts): the last messages and votes before the moment fill it.
        var shown = scene.Count(l => Public(lines[l]));
        if (shown < MinPublicLines)
            foreach (var l in day.Where(l => l != at && Public(lines[l]) && !scene.Contains(l)).TakeLast(FallbackLines + MinPublicLines - shown))
                scene.Add(l);
        scene.Add(at);
        return new ShortScript(match.Id, match.Number, rank, moment.Title, moment.Setup, moment.Caption,
            match.Seats.FirstOrDefault()?.Language ?? "", match.EndedAt,
            scene.OrderBy(l => position[l]).Select(l => lines[l]).ToList(), at, day.Select(l => lines[l]).ToList());
    }

    /// <summary>The moments of an answer that land on real event lines, once each, their scenes on real lines, cut to their limits.</summary>
    public static IReadOnlyList<CuratedMoment> Parse(string answer, IReadOnlySet<int> events, IReadOnlySet<string> labels, int max)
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
                if (!item.TryGetProperty("line", out var line) || !line.TryGetInt32(out var sequence) || !events.Contains(sequence)
                    || moments.Any(m => m.Sequence == sequence))
                    continue;
                var title = Text(item, "title", MaxTitle);
                if (title.Length == 0)
                    continue;
                var scene = item.TryGetProperty("lines", out var array) && array.ValueKind == JsonValueKind.Array
                    ? array.EnumerateArray().Select(l => l.ValueKind == JsonValueKind.Number ? l.GetRawText() : l.GetString() ?? "")
                        .Where(labels.Contains).Distinct().Take(MaxLines).ToList()
                    : [];
                var setup = Text(item, "setup", MaxSetup);
                moments.Add(new CuratedMoment(sequence, title, Text(item, "caption", MaxCaption), Text(item, "why", 200),
                    scene.Count > 0 ? scene : null, setup.Length > 0 ? setup : null));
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
