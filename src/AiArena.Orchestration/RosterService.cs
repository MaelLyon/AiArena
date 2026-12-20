using System.Text.Json;
using AiArena.Core.Agents;
using AiArena.Orchestration.Persistence;
using AiArena.Providers;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration;

/// <summary>
/// A roster entry as the administration reads and writes it. The prices, in USD per million
/// tokens, are set for models the catalog does not know; read back, they are the price in use.
/// </summary>
public sealed record RosterItem(string Model, double Weight, bool Enabled, decimal? InputPerMTok = null, decimal? OutputPerMTok = null);

/// <summary>What the administration needs to edit the roster.</summary>
/// <param name="Providers">Each known provider and whether its API key is set on this server.</param>
/// <param name="Suggestions">Model specs with a known price, to pick from.</param>
public sealed record RosterView(
    IReadOnlyList<RosterItem> Entries, IReadOnlyList<ProviderKey> Providers, IReadOnlyList<string> Suggestions, bool FromDatabase);

public sealed record ProviderKey(string Name, bool KeyConfigured);

/// <summary>
/// The models that may take a seat, and their weights. Starts from the configuration; once an
/// administrator saves a roster it is kept in the database and wins over the configuration,
/// across restarts. A change applies to matches planned afterwards: a planned match keeps its seats.
/// </summary>
public sealed class RosterService(
    ArenaSettings settings, IDbContextFactory<ArenaDbContext> contexts, PricingCatalog pricing, MatchStore store)
{
    public const string SettingKey = "roster";
    public const int MaxEntries = 20;
    public const double MaxWeight = 100;
    public const decimal MaxPricePerMTok = 1000m;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _fromDatabase;

    /// <summary>Applies the roster saved in the database, if any. A saved roster that is no longer valid is ignored.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        if (saved is null)
            return;
        var items = JsonSerializer.Deserialize<List<RosterItem>>(saved.Value, Json) ?? [];
        if (Validate(items) is null)
        {
            Apply(items);
            _fromDatabase = true;
        }
    }

    public RosterView View() => new(
        settings.Roster.Select(r => pricing.Find(RosterEntry.ModelId(r.Model)) is { } price && !r.IsSimulated
            ? new RosterItem(r.Model, r.Weight, r.Enabled, price.InputPerMTok, price.OutputPerMTok)
            : new RosterItem(r.Model, r.Weight, r.Enabled)).ToList(),
        ChatModelFactory.Providers.Select(p => new ProviderKey(p, ChatModelFactory.HasKey(p))).ToList(),
        Suggestions(),
        _fromDatabase);

    /// <summary>Checks, saves and applies a roster. Returns why it was refused, or null.</summary>
    public async Task<string?> SaveAsync(IReadOnlyList<RosterItem> items, DateTime now, CancellationToken ct = default)
    {
        items = items.Select(i => i with { Model = i.Model.Trim() }).ToList();
        if (Validate(items) is { } error)
            return error;

        await _gate.WaitAsync(ct);
        try
        {
            await store.EnsureCreatedAsync(ct);
            await using var db = await contexts.CreateDbContextAsync(ct);
            var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
            if (saved is null)
                db.Settings.Add(saved = new SettingEntity { Key = SettingKey });
            saved.Value = JsonSerializer.Serialize(items, Json);
            saved.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            Apply(items);
            _fromDatabase = true;
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Why a roster cannot be used, or null when it can.</summary>
    public string? Validate(IReadOnlyList<RosterItem> items)
    {
        if (items.Count == 0)
            return "Le roster est vide.";
        if (items.Count > MaxEntries)
            return $"Au plus {MaxEntries} modèles.";
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Model))
                return "Un modèle n'a pas de nom.";
            if (!double.IsFinite(item.Weight) || item.Weight is < 0 or > MaxWeight)
                return $"Poids de « {item.Model} » : entre 0 et {MaxWeight}.";
            // A price of 0 would hide the model's spending from the budget caps.
            if (item.InputPerMTok is { } input && input is <= 0 or > MaxPricePerMTok
                || item.OutputPerMTok is { } output && output is <= 0 or > MaxPricePerMTok)
                return $"Prix de « {item.Model} » : plus de 0 et au plus {MaxPricePerMTok} $ par million de tokens.";
            if (item.InputPerMTok is null != item.OutputPerMTok is null)
                return $"Prix de « {item.Model} » : donnez l'entrée et la sortie.";
        }
        if (items.GroupBy(i => i.Model, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            return $"« {twice.Key} » apparaît deux fois.";
        if (!items.Any(i => i.Enabled && i.Weight > 0))
            return "Il faut au moins un modèle activé avec un poids supérieur à 0.";

        foreach (var item in items.Where(i => i.Enabled && !IsSimulated(i.Model)))
        {
            var separator = item.Model.IndexOf(':');
            if (separator <= 0 || separator == item.Model.Length - 1)
                return $"« {item.Model} » doit s'écrire fournisseur:modèle.";
            var provider = item.Model[..separator].ToLowerInvariant();
            if (!ChatModelFactory.Providers.Contains(provider))
                return $"Fournisseur inconnu : « {provider} ».";
            if (!ChatModelFactory.HasKey(provider))
                return $"Pas de clé d'API pour « {provider} » sur ce serveur.";
            if (!settings.Budget.AllowUnpricedModels && item.InputPerMTok is null && pricing.Find(RosterEntry.ModelId(item.Model)) is null)
                return $"Prix inconnu pour « {item.Model} » : sa dépense ne pourrait pas être plafonnée.";
        }
        return null;
    }

    private void Apply(IReadOnlyList<RosterItem> items)
    {
        // Prices first: a model must be priced before it can take a seat.
        foreach (var item in items.Where(i => i.InputPerMTok is not null && !IsSimulated(i.Model)))
            pricing.Set(RosterEntry.ModelId(item.Model), new ModelPricing(item.InputPerMTok!.Value, item.OutputPerMTok!.Value));
        // One reference swap: a lineup being drawn sees either the old roster or the new one.
        settings.Roster = items.Select(i => new RosterEntry { Model = i.Model, Weight = i.Weight, Enabled = i.Enabled }).ToList();
    }

    private static bool IsSimulated(string model) => model.Equals("random", StringComparison.OrdinalIgnoreCase);

    private IReadOnlyList<string> Suggestions()
    {
        var specs = new List<string> { "random" };
        foreach (var id in pricing.Models.Order())
        {
            var provider = id switch
            {
                _ when id.StartsWith("claude-", StringComparison.OrdinalIgnoreCase) => "anthropic",
                _ when id.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase) => "gemini",
                _ when id.StartsWith("mistral-", StringComparison.OrdinalIgnoreCase) => "mistral",
                _ when id.StartsWith("deepseek-", StringComparison.OrdinalIgnoreCase) => "deepseek",
                _ => null,
            };
            if (provider is null)
                continue;
            // Mistral prices are keyed by family; its API takes the "-latest" alias.
            specs.Add(provider == "mistral" ? $"mistral:{id}-latest" : $"{provider}:{id}");
        }
        return specs;
    }
}
