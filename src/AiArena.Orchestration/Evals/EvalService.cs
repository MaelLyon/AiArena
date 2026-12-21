using System.Text.Json;
using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Evals;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Evals;

/// <summary>A choice of the decision: a move and the seats it may target.</summary>
public sealed record ScenarioOption(string Kind, IReadOnlyList<int> Targets, string Text);

/// <summary>A scenario as the administration shows it.</summary>
/// <param name="Role">The player's role, from its private state.</param>
/// <param name="Played">The move actually played in the source match.</param>
/// <param name="Last">Results of the last run that asked it, by model.</param>
public sealed record ScenarioView(
    Guid Id,
    long Number,
    string GameType,
    string Title,
    ScenarioStatus Status,
    ScenarioExpectation? Expectation,
    string? ExpectedBy,
    int Player,
    string PlayerName,
    string? Role,
    string Decision,
    int Round,
    IReadOnlyList<ScenarioOption> Options,
    IReadOnlyList<SeatName> Seats,
    IReadOnlyDictionary<string, string> PrivateState,
    string Language,
    string Memory,
    Guid? SourceMatchId,
    long? SourceMatchNumber,
    int? SourceAction,
    string? SourceModel,
    string? SourceIndicator,
    GameAction? Played,
    string? Notes,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<ModelResult> Last);

public sealed record SeatName(int Seat, string Name);

/// <summary>What the administrator changes; null leaves it as it is.</summary>
public sealed record ScenarioUpdate(string? Title = null, ScenarioStatus? Status = null, ScenarioExpectation? Expectation = null, string? Notes = null);

/// <summary>Exactly what a model is sent for this scenario, by the current prompter.</summary>
public sealed record ScenarioPrompt(string System, IReadOnlyList<string> History, string Instruction);

/// <param name="Passed">Trials passed, out of <see cref="Total"/>.</param>
/// <param name="AllPassed">Scenarios passed at every trial (pass^k): regularity.</param>
/// <param name="AnyPassed">Scenarios passed at least once (pass@k).</param>
public sealed record ModelResult(string Model, int Passed, int Total, int Scenarios, int AllPassed, int AnyPassed, decimal CostUsd)
{
    public double Rate => Total == 0 ? 0 : (double)Passed / Total;
}

public sealed record ScenarioCell(Guid ScenarioId, long Number, string Title, string Model, int Passed, int Total);

public sealed record EvalRunView(
    Guid Id,
    long Number,
    EvalRunStatus Status,
    string Trigger,
    IReadOnlyList<string> Models,
    int Trials,
    int Scenarios,
    int TrialsPlanned,
    int TrialsDone,
    decimal MaxCostUsd,
    decimal CostUsd,
    DateTime StartedAt,
    DateTime? EndedAt,
    string? Error,
    IReadOnlyList<ModelResult> Results);

public sealed record EvalRunDetail(EvalRunView Run, IReadOnlyList<ScenarioCell> Cells);

public sealed record EvalTrialView(
    int Index, Guid ScenarioId, long ScenarioNumber, string Model, int Trial, bool Passed, string Reason, GameAction? Action, string? TargetName,
    string? Thought, IReadOnlyList<string> Errors, int Attempts, decimal CostUsd, double DurationMs, ScenarioExpectation Expectation);

/// <param name="Models">Models asked; null or empty: the configured ones, else every enabled model of the roster.</param>
/// <param name="Trials">Trials per scenario and model; null: the configured default.</param>
/// <param name="MaxCostUsd">Ceiling of the run; null: the configured default.</param>
public sealed record EvalStartRequest(IReadOnlyList<string>? Models = null, int? Trials = null, decimal? MaxCostUsd = null);

/// <summary>
/// Settings of the evaluations, changed from the administration and kept in the database.
/// </summary>
/// <param name="Weekly">Run the battery every week, on <paramref name="Day"/> at <paramref name="HourUtc"/>.</param>
/// <param name="Models">Models asked by default; empty: every enabled model of the roster.</param>
/// <param name="Trials">Trials per scenario and model by default (k).</param>
/// <param name="MaxCostUsd">Ceiling of a run by default.</param>
public sealed record EvalSettings(bool Weekly, DayOfWeek Day, int HourUtc, IReadOnlyList<string> Models, int Trials, decimal MaxCostUsd)
{
    public static readonly EvalSettings Default = new(false, DayOfWeek.Monday, 3, [], 3, 1m);

    public const int MaxTrials = 20;
    public const decimal MaxRunCostUsd = 100m;

    public string? Validate()
    {
        if (Trials is < 1 or > MaxTrials)
            return $"Essais par scénario : de 1 à {MaxTrials}.";
        if (MaxCostUsd is <= 0 or > MaxRunCostUsd)
            return $"Plafond d'une exécution : plus de 0 et au plus {MaxRunCostUsd} $.";
        if (HourUtc is < 0 or > 23)
            return "Heure : de 0 à 23 (UTC).";
        return null;
    }
}

/// <summary>
/// The battery of frozen scenarios: made from real decisions, checked by the administrator,
/// put to models on demand or every week under a cost ceiling, graded by code. Runs spend the
/// arena's budget. One run at a time.
/// </summary>
public sealed class EvalService(
    IDbContextFactory<ArenaDbContext> contexts,
    MatchStore store,
    GameModuleCatalog games,
    IAgentFactory agents,
    BudgetGuard budget,
    ArenaSettings settings,
    TimeProvider time,
    ILogger<EvalService> logger,
    ArenaVersion? version = null)
{
    public const string SettingKey = "evals";
    public const string Neutral = "neutral";

    private static readonly JsonSerializerOptions Json = new(ArenaJson.Options) { WriteIndented = false };
    private readonly Lock _runLock = new();
    private (Guid Id, CancellationTokenSource Stop, Task Task)? _running;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ---- Settings -------------------------------------------------------------------------

    public async Task<EvalSettings> GetSettingsAsync(CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        return saved is not null && JsonSerializer.Deserialize<EvalSettings>(saved.Value, Json) is { } value && value.Validate() is null
            ? value
            : EvalSettings.Default;
    }

    public async Task<string?> SaveSettingsAsync(EvalSettings value, CancellationToken ct = default)
    {
        if (value.Validate() is { } error)
            return error;
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        if (saved is null)
            db.Settings.Add(saved = new SettingEntity { Key = SettingKey });
        saved.Value = JsonSerializer.Serialize(value with { Models = value.Models.Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList() }, Json);
        saved.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return null;
    }

    // ---- Scenarios ------------------------------------------------------------------------

    /// <summary>
    /// Freezes decision <paramref name="action"/> of a completed match. The game suggests an
    /// expected answer when its rules leave little doubt; the scenario waits for the
    /// administrator anyway. The same decision twice gives the same scenario.
    /// </summary>
    public async Task<(ScenarioView? Scenario, string? Error)> CreateFromMatchAsync(Guid matchId, int action, string? indicator, CancellationToken ct = default)
    {
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            if (await db.Scenarios.AsNoTracking().FirstOrDefaultAsync(s => s.SourceMatchId == matchId && s.SourceAction == action, ct) is { } existing)
                return (await ViewAsync(existing, ct), null);
        }

        var match = await store.GetAsync(matchId, ct);
        if (match is null || await store.LoadRecordAsync(matchId, ct) is not { } record)
            return (null, "Partie introuvable ou pas terminée.");
        if (games.Find(match.GameType) is not { } module)
            return (null, $"Jeu inconnu : {match.GameType}.");
        DecisionContext context;
        try
        {
            context = ScenarioCapture.Capture(module.Definition, record.Configuration, record.Actions, action);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return (null, $"Cette décision ne se reconstruit pas : {e.Message}");
        }

        var seat = match.Seats.Single(s => s.Seat == context.Player);
        var suggestion = module.SuggestExpectation(context);
        var entity = new ScenarioEntity
        {
            Id = Guid.NewGuid(),
            GameType = match.GameType,
            Title = $"Partie {match.Number} · {module.SeatName(context.Player)} ({seat.Role ?? "?"}) · {context.Request.Kind} · tour {RoundOf(context)}",
            Status = ScenarioStatus.Draft,
            ExpectationJson = suggestion is null ? null : JsonSerializer.Serialize(suggestion, Json),
            ExpectedBy = suggestion is null ? null : "rules",
            ContextJson = JsonSerializer.Serialize(context, Json),
            Language = seat.Language,
            Memory = seat.Memory,
            SourceMatchId = match.Id,
            SourceMatchNumber = match.Number,
            SourceAction = action,
            SourceModel = seat.Model,
            SourceIndicator = indicator,
            SourceActionJson = JsonSerializer.Serialize(record.Actions[action].Action, Json),
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            entity.Number = await db.Scenarios.AnyAsync(ct) ? await db.Scenarios.MaxAsync(s => s.Number, ct) + 1 : 1;
            db.Scenarios.Add(entity);
            await db.SaveChangesAsync(ct);
        }
        return (await ViewAsync(entity, ct), null);
    }

    public async Task<IReadOnlyList<ScenarioView>> ListAsync(ScenarioStatus? status, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var query = db.Scenarios.AsNoTracking();
        if (status is { } s)
            query = query.Where(x => x.Status == s);
        var list = await query.OrderByDescending(x => x.Number).ToListAsync(ct);
        var views = new List<ScenarioView>();
        foreach (var entity in list)
            views.Add(await ViewAsync(entity, ct));
        return views;
    }

    public async Task<ScenarioView?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Scenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct) is { } entity ? await ViewAsync(entity, ct) : null;
    }

    /// <summary>Changes a scenario. A written expectation becomes the administrator's. Returns why it was refused, or null.</summary>
    public async Task<string?> UpdateAsync(Guid id, ScenarioUpdate update, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (await db.Scenarios.FirstOrDefaultAsync(s => s.Id == id, ct) is not { } entity)
            return "Scénario introuvable.";
        var context = JsonSerializer.Deserialize<DecisionContext>(entity.ContextJson, Json)!;
        if (update.Expectation is { } expectation)
        {
            if (CheckExpectation(expectation, context) is { } error)
                return error;
            entity.ExpectationJson = JsonSerializer.Serialize(expectation, Json);
            entity.ExpectedBy = "admin";
        }
        if (update.Status is { } status)
        {
            var current = entity.ExpectationJson is null ? null : JsonSerializer.Deserialize<ScenarioExpectation>(entity.ExpectationJson, Json);
            if (status == ScenarioStatus.Validated && (current is null || current.IsEmpty))
                return "Un scénario sans réponse attendue ne peut pas être validé.";
            entity.Status = status;
        }
        if (update.Title is { } title)
            entity.Title = title.Trim() is { Length: > 0 and <= 200 } t ? t : entity.Title;
        if (update.Notes is { } notes)
            entity.Notes = notes.Length <= 2000 ? notes : notes[..2000];
        entity.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return null;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Scenarios.Where(s => s.Id == id).ExecuteDeleteAsync(ct) > 0;
    }

    /// <summary>The prompt the current prompter writes for this scenario, to read exactly what models are asked.</summary>
    public async Task<ScenarioPrompt?> PromptAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (await db.Scenarios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct) is not { } entity || games.Find(entity.GameType) is not { } module)
            return null;
        var context = JsonSerializer.Deserialize<DecisionContext>(entity.ContextJson, Json)!;
        var profile = new AgentProfile(entity.Language, Neutral, MemoryPolicy.Parse(entity.Memory));
        var prompter = module.CreatePrompter();
        return new ScenarioPrompt(
            prompter.BuildSystemPrompt(context, profile),
            prompter.RenderHistory(context, profile.MemoryPolicy.Apply(context.VisibleEvents)),
            prompter.BuildInstruction(context, profile));
    }

    private static string? CheckExpectation(ScenarioExpectation expectation, DecisionContext context)
    {
        var seats = context.Configuration.PlayerCount;
        var targets = (expectation.AcceptedTargets ?? []).Concat(expectation.RejectedTargets ?? []);
        if (targets.Any(t => t < 0 || t >= seats))
            return "Une cible n'est pas un joueur de la partie.";
        var kinds = context.Request.Options.Select(o => o.Kind).ToHashSet();
        if (expectation.Actions?.FirstOrDefault(a => !kinds.Contains(a)) is { } unknown)
            return $"« {unknown} » n'est pas un choix de cette décision.";
        if ((expectation.AcceptedTargets ?? []).Intersect(expectation.RejectedTargets ?? []).Any())
            return "Un joueur ne peut pas être à la fois attendu et refusé.";
        return null;
    }

    private static int RoundOf(DecisionContext context) => context.VisibleEvents.Count > 0 ? context.VisibleEvents[^1].Round : 0;

    private async Task<ScenarioView> ViewAsync(ScenarioEntity entity, CancellationToken ct)
    {
        var context = JsonSerializer.Deserialize<DecisionContext>(entity.ContextJson, Json)!;
        var module = games.Find(entity.GameType);
        string Name(int seat) => module?.SeatName(seat) ?? $"#{seat}";
        var options = context.Request.Options.Select(o => new ScenarioOption(o.Kind, o.ValidTargets, o.Text.ToString())).ToList();
        return new ScenarioView(
            entity.Id, entity.Number, entity.GameType, entity.Title, entity.Status,
            entity.ExpectationJson is null ? null : JsonSerializer.Deserialize<ScenarioExpectation>(entity.ExpectationJson, Json),
            entity.ExpectedBy, context.Player, Name(context.Player), context.PrivateState.GetValueOrDefault("role"), context.Request.Kind,
            RoundOf(context), options,
            Enumerable.Range(0, context.Configuration.PlayerCount).Select(s => new SeatName(s, Name(s))).ToList(),
            context.PrivateState, entity.Language, entity.Memory,
            entity.SourceMatchId, entity.SourceMatchNumber, entity.SourceAction, entity.SourceModel, entity.SourceIndicator,
            entity.SourceActionJson is null ? null : JsonSerializer.Deserialize<GameAction>(entity.SourceActionJson, Json),
            entity.Notes, entity.CreatedAt, entity.UpdatedAt,
            await LastResultsAsync(entity.Id, ct));
    }

    private async Task<IReadOnlyList<ModelResult>> LastResultsAsync(Guid scenario, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var lastRun = await db.EvalTrials.AsNoTracking().Where(t => t.ScenarioId == scenario)
            .Join(db.EvalRuns, t => t.RunId, r => r.Id, (t, r) => r)
            .OrderByDescending(r => r.Number).Select(r => r.Id).FirstOrDefaultAsync(ct);
        if (lastRun == Guid.Empty)
            return [];
        var trials = await db.EvalTrials.AsNoTracking().Where(t => t.RunId == lastRun && t.ScenarioId == scenario).ToListAsync(ct);
        return Results(trials);
    }

    // ---- Runs -----------------------------------------------------------------------------

    public Guid? RunningId { get { lock (_runLock) return _running?.Id; } }

    /// <summary>
    /// Starts a run in the background: every validated scenario, asked to every model, k times.
    /// Returns the run, or why it cannot start.
    /// </summary>
    public async Task<(EvalRunView? Run, string? Error)> StartAsync(EvalStartRequest request, string trigger, CancellationToken ct = default)
    {
        var defaults = await GetSettingsAsync(ct);
        var models = (request.Models is { Count: > 0 } asked ? asked : defaults.Models.Count > 0 ? defaults.Models
                : settings.Roster.Where(r => r.Enabled && !r.IsSimulated).Select(r => r.Model).ToList())
            .Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList();
        var trials = request.Trials ?? defaults.Trials;
        var ceiling = request.MaxCostUsd ?? defaults.MaxCostUsd;
        if ((defaults with { Trials = trials, MaxCostUsd = ceiling }).Validate() is { } invalid)
            return (null, invalid);
        if (models.Count == 0)
            return (null, "Aucun modèle à évaluer.");

        List<ScenarioEntity> scenarios;
        await using (var db = await contexts.CreateDbContextAsync(ct))
            scenarios = await db.Scenarios.AsNoTracking().Where(s => s.Status == ScenarioStatus.Validated).OrderBy(s => s.Number).ToListAsync(ct);
        if (scenarios.Count == 0)
            return (null, "Aucun scénario validé.");

        // A model that cannot be built (unknown provider, missing key) fails now, not mid-run.
        foreach (var model in models)
        {
            try
            {
                var first = scenarios[0];
                agents.Create(new SeatPlan(model, Neutral, first.Memory, first.Language), 0,
                    JsonSerializer.Deserialize<DecisionContext>(first.ContextJson, Json)!.Configuration);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                return (null, $"Modèle « {model} » inutilisable : {e.Message}");
            }
        }
        if (!(await budget.GetStatusAsync(ct)).CanAfford(ceiling))
            return (null, $"Budget du jour ou du mois insuffisant pour un plafond de {ceiling:0.##} $.");

        EvalRunEntity run;
        lock (_runLock)
        {
            if (_running is not null)
                return (null, "Une exécution est déjà en cours.");
            run = new EvalRunEntity
            {
                Id = Guid.NewGuid(),
                Status = EvalRunStatus.Running,
                Trigger = trigger,
                ModelsJson = JsonSerializer.Serialize(models, Json),
                Trials = trials,
                Scenarios = scenarios.Count,
                TrialsPlanned = trials * scenarios.Count * models.Count,
                MaxCostUsd = ceiling,
                StartedAt = Now,
                Version = version?.Id,
            };
            _running = (run.Id, new CancellationTokenSource(), Task.CompletedTask);
        }
        try
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            run.Number = await db.EvalRuns.AnyAsync(ct) ? await db.EvalRuns.MaxAsync(r => r.Number, ct) + 1 : 1;
            db.EvalRuns.Add(run);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            lock (_runLock)
                _running = null;
            throw;
        }

        var stop = _running!.Value.Stop;
        var task = Task.Run(() => PlayAsync(run, models, scenarios, stop.Token));
        lock (_runLock)
            _running = (run.Id, stop, task);
        logger.LogInformation("Evaluation run #{Number} started ({Trigger}): {Scenarios} scenarios, {Models} models, {Trials} trials, ceiling {Ceiling} USD.",
            run.Number, trigger, scenarios.Count, models.Count, trials, ceiling);
        return (await RunViewAsync(run, ct), null);
    }

    /// <summary>Stops the run in progress; the trials played are kept. False when none is running.</summary>
    public bool Stop(Guid id)
    {
        lock (_runLock)
        {
            if (_running is not { } running || running.Id != id)
                return false;
            running.Stop.Cancel();
            return true;
        }
    }

    /// <summary>Waits for the run in progress, if any (tests, shutdown).</summary>
    public Task WaitAsync()
    {
        lock (_runLock)
            return _running?.Task ?? Task.CompletedTask;
    }

    /// <summary>Runs left "running" by a crash or a restart: closed as failed, with what they played.</summary>
    public async Task CloseInterruptedAsync(CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var running = RunningId;
        foreach (var run in await db.EvalRuns.Where(r => r.Status == EvalRunStatus.Running && r.Id != running).ToListAsync(ct))
        {
            run.Status = EvalRunStatus.Failed;
            run.Error = "Interrompue par un redémarrage.";
            run.EndedAt = Now;
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task PlayAsync(EvalRunEntity run, IReadOnlyList<string> models, IReadOnlyList<ScenarioEntity> scenarios, CancellationToken stop)
    {
        var status = EvalRunStatus.Completed;
        string? error = null;
        var index = 0;
        var spent = 0m;
        try
        {
            var prepared = scenarios.Select(s => (Entity: s, Context: JsonSerializer.Deserialize<DecisionContext>(s.ContextJson, Json)!,
                Expectation: JsonSerializer.Deserialize<ScenarioExpectation>(s.ExpectationJson!, Json)!)).ToList();
            var timeout = TimeSpan.FromSeconds(settings.DecisionTimeoutSeconds);

            // Trial by trial over the whole battery: a run stopped by its ceiling covers every
            // scenario and every model alike, with fewer trials.
            for (var trial = 1; trial <= run.Trials && status == EvalRunStatus.Completed; trial++)
            {
                foreach (var (entity, context, expectation) in prepared)
                {
                    if (stop.IsCancellationRequested)
                    {
                        (status, error) = (EvalRunStatus.Stopped, "Arrêtée par l'administrateur.");
                        break;
                    }
                    if (spent >= run.MaxCostUsd)
                    {
                        (status, error) = (EvalRunStatus.Stopped, $"Plafond de {run.MaxCostUsd:0.##} $ atteint.");
                        break;
                    }
                    if ((await budget.GetStatusAsync(stop)).Remaining <= 0)
                    {
                        (status, error) = (EvalRunStatus.Stopped, "Budget du jour ou du mois épuisé.");
                        break;
                    }

                    // The models answer the same scenario at once.
                    var answers = await Task.WhenAll(models.Select(async model =>
                    {
                        var agent = agents.Create(new SeatPlan(model, Neutral, entity.Memory, entity.Language), context.Player, context.Configuration);
                        return (Model: model, Answer: await ScenarioTrial.AskAsync(agent, context, settings.MaxAttempts, timeout, stop));
                    }));

                    await using var db = await contexts.CreateDbContextAsync(CancellationToken.None);
                    foreach (var (model, answer) in answers)
                    {
                        var grade = ScenarioGrader.Grade(expectation, answer.Action);
                        db.EvalTrials.Add(new EvalTrialEntity
                        {
                            RunId = run.Id,
                            Index = index++,
                            ScenarioId = entity.Id,
                            Model = model,
                            Trial = trial,
                            Passed = grade.Passed,
                            Reason = grade.Reason.Length <= 500 ? grade.Reason : grade.Reason[..500],
                            ExpectationJson = JsonSerializer.Serialize(expectation, Json),
                            ActionJson = answer.Action is null ? null : JsonSerializer.Serialize(answer.Action, Json),
                            Thought = answer.Thought,
                            ErrorsJson = JsonSerializer.Serialize(answer.Errors, Json),
                            Attempts = answer.Attempts,
                            CostUsd = answer.Usage.CostUsd,
                            InputTokens = answer.Usage.InputTokens + answer.Usage.CacheReadTokens + answer.Usage.CacheWriteTokens,
                            OutputTokens = answer.Usage.OutputTokens,
                            DurationMs = answer.Duration.TotalMilliseconds,
                            At = Now,
                        });
                        spent += answer.Usage.CostUsd;
                    }
                    var saved = await db.EvalRuns.SingleAsync(r => r.Id == run.Id, CancellationToken.None);
                    saved.TrialsDone = index;
                    saved.CostUsd = spent;
                    await db.SaveChangesAsync(CancellationToken.None);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            (status, error) = (EvalRunStatus.Stopped, "Arrêtée par l'administrateur.");
        }
        catch (Exception e)
        {
            logger.LogError(e, "Evaluation run #{Number} failed.", run.Number);
            (status, error) = (EvalRunStatus.Failed, e.Message.Length <= 500 ? e.Message : e.Message[..500]);
        }
        finally
        {
            try
            {
                await using var db = await contexts.CreateDbContextAsync(CancellationToken.None);
                var saved = await db.EvalRuns.SingleAsync(r => r.Id == run.Id, CancellationToken.None);
                saved.Status = status;
                saved.Error = error;
                saved.EndedAt = Now;
                await db.SaveChangesAsync(CancellationToken.None);
                logger.LogInformation("Evaluation run #{Number}: {Status} after {Trials} trials, {Cost:0.0000} USD.", run.Number, status, index, spent);
            }
            finally
            {
                lock (_runLock)
                    _running = null;
            }
        }
    }

    public async Task<IReadOnlyList<EvalRunView>> RunsAsync(int count, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var runs = await db.EvalRuns.AsNoTracking().OrderByDescending(r => r.Number).Take(Math.Clamp(count, 1, 100)).ToListAsync(ct);
        var views = new List<EvalRunView>();
        foreach (var run in runs)
            views.Add(await RunViewAsync(run, ct));
        return views;
    }

    public async Task<EvalRunDetail?> RunAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (await db.EvalRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) is not { } run)
            return null;
        var trials = await db.EvalTrials.AsNoTracking().Where(t => t.RunId == id).ToListAsync(ct);
        var ids = trials.Select(t => t.ScenarioId).Distinct().ToList();
        var scenarios = await db.Scenarios.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var cells = trials.GroupBy(t => (t.ScenarioId, t.Model))
            .Select(g => new ScenarioCell(g.Key.ScenarioId, scenarios.GetValueOrDefault(g.Key.ScenarioId)?.Number ?? 0,
                scenarios.GetValueOrDefault(g.Key.ScenarioId)?.Title ?? "(supprimé)", g.Key.Model, g.Count(t => t.Passed), g.Count()))
            .OrderBy(c => c.Number).ThenBy(c => c.Model).ToList();
        return new EvalRunDetail(await RunViewAsync(run, ct), cells);
    }

    /// <summary>The answers of a run, for one scenario and/or one model.</summary>
    public async Task<IReadOnlyList<EvalTrialView>> TrialsAsync(Guid run, Guid? scenario, string? model, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var query = db.EvalTrials.AsNoTracking().Where(t => t.RunId == run);
        if (scenario is { } s)
            query = query.Where(t => t.ScenarioId == s);
        if (model is not null)
            query = query.Where(t => t.Model == model);
        var trials = await query.OrderBy(t => t.Index).Take(500).ToListAsync(ct);
        var ids = trials.Select(t => t.ScenarioId).Distinct().ToList();
        var scenarios = await db.Scenarios.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return trials.Select(t =>
        {
            var action = t.ActionJson is null ? null : JsonSerializer.Deserialize<GameAction>(t.ActionJson, Json);
            var gameType = scenarios.GetValueOrDefault(t.ScenarioId)?.GameType;
            var targetName = action?.Target is { } target && gameType is not null && games.Find(gameType) is { } module ? module.SeatName(target) : null;
            return new EvalTrialView(t.Index, t.ScenarioId, scenarios.GetValueOrDefault(t.ScenarioId)?.Number ?? 0, t.Model, t.Trial, t.Passed, t.Reason,
                action, targetName, t.Thought, JsonSerializer.Deserialize<List<string>>(t.ErrorsJson, Json) ?? [], t.Attempts, t.CostUsd, t.DurationMs,
                JsonSerializer.Deserialize<ScenarioExpectation>(t.ExpectationJson, Json)!);
        }).ToList();
    }

    private async Task<EvalRunView> RunViewAsync(EvalRunEntity run, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var trials = await db.EvalTrials.AsNoTracking().Where(t => t.RunId == run.Id).ToListAsync(ct);
        return new EvalRunView(run.Id, run.Number, run.Status, run.Trigger, JsonSerializer.Deserialize<List<string>>(run.ModelsJson, Json) ?? [],
            run.Trials, run.Scenarios, run.TrialsPlanned, run.TrialsDone, run.MaxCostUsd, run.CostUsd, run.StartedAt, run.EndedAt, run.Error,
            Results(trials));
    }

    private static IReadOnlyList<ModelResult> Results(IEnumerable<EvalTrialEntity> trials) =>
        trials.GroupBy(t => t.Model).Select(g =>
        {
            var byScenario = g.GroupBy(t => t.ScenarioId).ToList();
            return new ModelResult(g.Key, g.Count(t => t.Passed), g.Count(), byScenario.Count,
                byScenario.Count(s => s.All(t => t.Passed)), byScenario.Count(s => s.Any(t => t.Passed)), g.Sum(t => t.CostUsd));
        }).OrderByDescending(r => r.Rate).ThenBy(r => r.Model).ToList();
}
