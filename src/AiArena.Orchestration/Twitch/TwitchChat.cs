using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using AiArena.Orchestration.Betting;

namespace AiArena.Orchestration.Twitch;

/// <summary>Writes in the channel's chat as the channel (right user:write:chat).</summary>
public static class TwitchChat
{
    public const int MaxLength = 500;

    /// <summary>Sends a message, as a reply when <paramref name="replyTo"/> is a message id. Nothing without the right.</summary>
    public static async Task SayAsync(TwitchApi api, string text, string? replyTo, CancellationToken ct)
    {
        if (!api.Grants(TwitchConnection.WriteChatScope))
            return;
        var broadcaster = await api.BroadcasterIdAsync(ct);
        var body = new JsonObject
        {
            ["broadcaster_id"] = broadcaster,
            ["sender_id"] = broadcaster,
            ["message"] = text.Length <= MaxLength ? text : text[..(MaxLength - 1)] + "…",
        };
        if (replyTo is not null)
            body["reply_parent_message_id"] = replyTo;
        await api.SendAsync(HttpMethod.Post, "/chat/messages", body, ct);
    }

    /// <summary>Lowercase, without accents nor separators: "Petite-Fille" and "petite fille" read the same.</summary>
    public static string Fold(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c))
                builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }
}
