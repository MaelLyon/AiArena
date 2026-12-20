using AiArena.Core.Agents.Llm;
using AiArena.Providers;

namespace AiArena.Orchestration;

/// <summary>Checks that the models of a match answer before it starts.</summary>
public interface IModelProbe
{
    /// <summary>Why the model cannot play, or null when it answered.</summary>
    Task<string?> CheckAsync(string model, CancellationToken ct);
}

/// <summary>
/// Sends each model a request of a few tokens. A provider can list a model it then refuses
/// (retired, or closed to new accounts): only a real call tells whether this account may use it.
/// </summary>
public sealed class ModelProbe(ChatModelFactory models) : IModelProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(45);
    private static readonly ChatRequest Ping = new("Answer with the single word OK.", [], "OK?", 64);

    public async Task<string?> CheckAsync(string model, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            await models.Create(model).CompleteAsync(Ping, timeout.Token);
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return "pas de réponse en 45 s";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            var message = e.Message.ReplaceLineEndings(" ");
            return message.Length > 300 ? message[..300] + "…" : message;
        }
    }
}
