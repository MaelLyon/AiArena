using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AiArena.Providers;

public sealed class ProviderException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>POST JSON with a short retry on rate limits and transient server errors.</summary>
internal static class HttpJson
{
    private const int MaxRetries = 2;

    public static Task<JsonDocument> PostAsync(
        HttpClient http, Uri url, JsonNode body, Action<HttpRequestHeaders> headers, string provider, CancellationToken cancellationToken) =>
        SendAsync(http, HttpMethod.Post, url, body, headers, provider, cancellationToken);

    /// <summary>Any method; <paramref name="body"/> null sends none. An empty answer parses as {}.</summary>
    public static async Task<JsonDocument> SendAsync(
        HttpClient http, HttpMethod method, Uri url, JsonNode? body, Action<HttpRequestHeaders> headers, string provider,
        CancellationToken cancellationToken)
    {
        var payload = body?.ToJsonString();
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, url)
            {
                Content = payload is null ? null : new StringContent(payload, Encoding.UTF8, "application/json"),
            };
            headers(request.Headers);

            using var response = await http.SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
                return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);

            var transient = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError
                or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
            if (!transient || attempt >= MaxRetries)
                throw new ProviderException($"{provider} returned {(int)response.StatusCode}: {Truncate(text)}", response.StatusCode);

            var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Math.Pow(2, attempt + 1));
            await Task.Delay(delay < TimeSpan.FromSeconds(30) ? delay : TimeSpan.FromSeconds(30), cancellationToken);
        }
    }

    private static string Truncate(string text) => text.Length <= 500 ? text : text[..500] + "…";

    public static long Long(JsonElement element, params string[] path)
    {
        foreach (var name in path)
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
                return 0;
        return element.ValueKind == JsonValueKind.Number ? element.GetInt64() : 0;
    }

    public static string? String(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
