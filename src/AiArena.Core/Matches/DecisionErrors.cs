namespace AiArena.Core.Matches;

/// <summary>
/// The kinds of rejected answers, read from the messages <see cref="MatchRunner"/> records for a
/// decision (<see cref="RecordedAction.Errors"/>). Each kind points at a different fix: the
/// prompt, the reply format, the token limit, the timeout, or the provider.
/// </summary>
public static class DecisionErrors
{
    /// <summary>No usable JSON in the reply: missing, malformed, without an action, or an unknown player.</summary>
    public const string Unreadable = "error_unreadable";

    /// <summary>The reply stopped at the token limit before its JSON was complete.</summary>
    public const string Truncated = "error_truncated";

    /// <summary>A readable answer the rules refuse: an action, a target or an amount not allowed then.</summary>
    public const string Illegal = "error_illegal";

    /// <summary>No answer within the decision's time limit.</summary>
    public const string Timeout = "error_timeout";

    /// <summary>The provider failed: an HTTP error (quota, overload, server) or a network failure.</summary>
    public const string Provider = "error_provider";

    /// <summary>The model refused to answer (its safety rules).</summary>
    public const string Refusal = "error_refusal";

    /// <summary>Any other failure of the agent: a bug on our side, most likely.</summary>
    public const string Other = "error_other";

    public static IReadOnlyList<string> Kinds { get; } = [Unreadable, Truncated, Illegal, Timeout, Provider, Refusal, Other];

    /// <summary>The kind of one recorded error message.</summary>
    public static string Classify(string error)
    {
        if (error.StartsWith("Timeout after", StringComparison.Ordinal))
            return Timeout;
        if (error.StartsWith("Invalid reply:", StringComparison.Ordinal))
        {
            if (error.Contains("refused to answer", StringComparison.Ordinal))
                return Refusal;
            return error.Contains("truncated by the token limit", StringComparison.Ordinal) ? Truncated : Unreadable;
        }
        if (error.StartsWith("Agent error:", StringComparison.Ordinal))
            return error.Contains("ProviderException", StringComparison.Ordinal)
                   || error.Contains("HttpRequestException", StringComparison.Ordinal)
                   || error.Contains("IOException", StringComparison.Ordinal)
                   || error.Contains("SocketException", StringComparison.Ordinal)
                ? Provider
                : Other;
        // What remains is the rules' answer to a readable reply (DecisionRequest.Check, IGameEngine.Validate).
        return Illegal;
    }

    /// <summary>The kinds met in a decision's errors, each once.</summary>
    public static IReadOnlySet<string> KindsOf(IEnumerable<string> errors) => errors.Select(Classify).ToHashSet();
}
