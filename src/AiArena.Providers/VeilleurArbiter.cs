using System.Net.Http.Json;
using System.Text.Json;
using AiArena.Core.Games;

namespace AiArena.Providers;

/// <summary>
/// Asks deploy/veilleur how much each candidate wants to speak. No retry: the game has its own
/// way to go on, and the runner sets the time limit.
/// </summary>
public sealed class VeilleurArbiter(HttpClient http, Uri url, string? token = null, string source = "arena") : IFloorArbiter
{
    private sealed record Answer(List<double>? Urges);

    /// <summary>What the daily jury reads (deploy/veilleur/JURY.md), for these matches only: JSON.</summary>
    public async Task<string> JuryAsync(IEnumerable<Guid> matches, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, new Uri(url, "/jury?parties=" + string.Join(',', matches.Select(m => $"{source}-{m:N}"))));
        if (!string.IsNullOrEmpty(token))
            message.Headers.Authorization = new("Bearer", token);
        using var response = await http.SendAsync(message, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new ProviderException($"Veilleur returned {(int)response.StatusCode}.", response.StatusCode);
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PlayerInterest>> ScoreAsync(FloorRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(url, "/urges"))
        {
            Content = JsonContent.Create(new
            {
                signals = request.Signals.Select(s => new { s.Name, s.Effect }),
                importances = request.Signals.Select(s => s.Importance),
                players = request.Candidates.Select(c => new { c.Sensitivity, c.Values, c.Player }),
                // For its dashboard only.
                match = $"{source}-{request.Match:N}",
                debate = request.Debate,
            }, options: JsonSerializerOptions.Web),
        };
        if (!string.IsNullOrEmpty(token))
            message.Headers.Authorization = new("Bearer", token);

        using var response = await http.SendAsync(message, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new ProviderException($"Veilleur returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(cancellationToken)}", response.StatusCode);
        var urges = (await response.Content.ReadFromJsonAsync<Answer>(JsonSerializerOptions.Web, cancellationToken))?.Urges;
        if (urges is null || urges.Count != request.Candidates.Count || urges.Any(u => !double.IsFinite(u) || u is < 0 or > 1))
            throw new ProviderException("Veilleur returned an unusable answer.");
        return request.Candidates.Select((c, i) => new PlayerInterest(c.Player, Math.Round(urges[i], 3))).ToList();
    }
}
