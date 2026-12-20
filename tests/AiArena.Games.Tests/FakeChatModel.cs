using System.Text.RegularExpressions;
using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;

namespace AiArena.Games.Tests;

/// <summary>Scripted model: records every request and answers with <paramref name="reply"/>.</summary>
internal sealed partial class FakeChatModel(Func<ChatRequest, string> reply, decimal costPerCall = 0.001m, string? stopReason = null) : IChatModel
{
    public List<ChatRequest> Requests { get; } = [];
    public string Provider => "fake";
    public string Model => "fake-model";

    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken)
    {
        lock (Requests) Requests.Add(request);
        var usage = new ModelUsage(InputTokens: 100, OutputTokens: 20, CacheReadTokens: 50, CostUsd: costPerCall, Calls: 1);
        return Task.FromResult(new ChatResponse(reply(request), usage, Model, stopReason));
    }

    /// <summary>
    /// Follows the instruction like a cooperative model: prefers "ready" in discussions,
    /// otherwise the first allowed action with its first valid target.
    /// </summary>
    public static string FollowRules(ChatRequest request)
    {
        var options = request.Instruction.Split('\n').Where(l => l.StartsWith("- \"")).ToList();
        var line = options.FirstOrDefault(l => l.StartsWith("- \"ready\"")) ?? options[0];
        var action = line.Split('"')[1];
        var target = SeatPattern().Match(line) is { Success: true } m ? m.Groups[1].Value : null;
        var text = line.Contains("text (required)") ? "\"text\": \"Bonjour à tous\", " : "";
        var targetField = target is null ? "" : $"\"target\": {target}, ";
        // Fenced and with a null field, like many real models answer.
        return "```json\n{ \"thought\": \"Je suis la règle.\", \"action\": \"" + action + "\", " + text + targetField + "\"amount\": null }\n```";
    }

    [GeneratedRegex(@"\(#(\d+)\)")]
    private static partial Regex SeatPattern();
}
