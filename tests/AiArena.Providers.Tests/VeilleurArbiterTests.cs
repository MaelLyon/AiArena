using System.Net;
using System.Text.Json;
using AiArena.Core.Games;
using AiArena.Providers;

namespace AiArena.Providers.Tests;

public class VeilleurArbiterTests
{
    private static readonly FloorRequest Request = new(
        [new FloorSignal("accused", "up", 0.9, "you are accused"), new FloorSignal("just_spoke", "down", 0.8)],
        [new FloorCandidate(3, [1, 0], 0.7), new FloorCandidate(5, [0, 0.5])]);

    private sealed class Handler(HttpStatusCode status, string answer) : HttpMessageHandler
    {
        public string? Body, Authorization, Address;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = request.Content is { } content ? await content.ReadAsStringAsync(cancellationToken) : null;
            Address = request.RequestUri?.PathAndQuery;
            Authorization = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(status) { Content = new StringContent(answer) };
        }
    }

    [Fact]
    public async Task Sends_the_values_and_reads_one_urge_per_player()
    {
        var handler = new Handler(HttpStatusCode.OK, """{"urges": [0.93, 0.02]}""");
        var urges = await new VeilleurArbiter(new HttpClient(handler), new Uri("http://localhost:8787"), "jeton").ScoreAsync(Request, default);

        Assert.Equal([new PlayerInterest(3, 0.93), new PlayerInterest(5, 0.02)], urges);
        Assert.Equal("Bearer jeton", handler.Authorization);
        var body = JsonDocument.Parse(handler.Body!).RootElement;
        Assert.Equal("down", body.GetProperty("signals")[1].GetProperty("effect").GetString());
        Assert.Equal(0.7, body.GetProperty("players")[0].GetProperty("sensitivity").GetDouble());
        Assert.DoesNotContain("you are accused", handler.Body);
        Assert.Equal(5, body.GetProperty("players")[1].GetProperty("player").GetInt32());
    }

    [Fact]
    public async Task Sends_the_debate_for_the_dashboard()
    {
        var handler = new Handler(HttpStatusCode.OK, """{"urges": [0.93, 0.02]}""");
        var match = Guid.NewGuid();
        var request = Request with
        {
            Match = match,
            Debate = new FloorDebate(12.5, [new FloorSeat(3, "Alice", true)], [new FloorEvent("message", 10, 3, Text: "Bonjour")]),
        };
        await new VeilleurArbiter(new HttpClient(handler), new Uri("http://localhost:8787"), source: "prd").ScoreAsync(request, default);

        var body = JsonDocument.Parse(handler.Body!).RootElement;
        Assert.Equal($"prd-{match:N}", body.GetProperty("match").GetString());
        Assert.Equal("Bonjour", body.GetProperty("debate").GetProperty("events")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Asks_the_jury_file_for_the_given_matches_only()
    {
        var handler = new Handler(HttpStatusCode.OK, """{"dossier": 1}""");
        var match = Guid.NewGuid();
        Assert.Equal("""{"dossier": 1}""", await new VeilleurArbiter(new HttpClient(handler), new Uri("http://localhost:8787"), "jeton", "prd").JuryAsync([match], default));

        Assert.Equal($"/jury?parties=prd-{match:N}", handler.Address);
        Assert.Equal("Bearer jeton", handler.Authorization);
        await Assert.ThrowsAsync<ProviderException>(() =>
            new VeilleurArbiter(new HttpClient(new Handler(HttpStatusCode.Unauthorized, "{}")), new Uri("http://localhost:8787")).JuryAsync([match], default));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error": "signals"}""")]
    [InlineData(HttpStatusCode.OK, """{"urges": [0.9]}""")]
    [InlineData(HttpStatusCode.OK, """{"urges": [0.9, 7]}""")]
    [InlineData(HttpStatusCode.OK, "{}")]
    public async Task Refuses_errors_and_unusable_answers(HttpStatusCode status, string answer) =>
        await Assert.ThrowsAsync<ProviderException>(() =>
            new VeilleurArbiter(new HttpClient(new Handler(status, answer)), new Uri("http://localhost:8787")).ScoreAsync(Request, default));
}
