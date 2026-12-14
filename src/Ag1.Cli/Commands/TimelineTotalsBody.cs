namespace Ag1.Cli.Commands;

/// <summary>What a timeline's entries add up to; each count by its key is absent from none, empty when there are none.</summary>
/// <param name="Turns">Turns started.</param>
/// <param name="TurnOutcomes">Ended turns by outcome.</param>
/// <param name="Requests">Answered model requests.</param>
/// <param name="InputTokens">Their input tokens, cached ones included.</param>
/// <param name="CachedTokens">Their input tokens read from the cache.</param>
/// <param name="CacheWriteTokens">Their input tokens written to the cache.</param>
/// <param name="OutputTokens">Their output tokens.</param>
/// <param name="ReasoningTokens">The reasoning among them.</param>
/// <param name="RequestMs">Their times from send to answer, added up.</param>
/// <param name="Retries">Retries scheduled.</param>
/// <param name="RetryCodes">Retries by the code of the failure.</param>
/// <param name="Rebases">Rebases.</param>
/// <param name="RebaseReasons">Rebases by reason.</param>
/// <param name="CacheLostTokens">The rebases' estimates of the tokens the cache lost, added up.</param>
/// <param name="Compactions">Compactions activated.</param>
/// <param name="CompactionsAbandoned">Compactions abandoned.</param>
/// <param name="GuardBlocks">Calls the repetition guard blocked.</param>
/// <param name="GuardTools">Those by tool.</param>
/// <param name="GoalStalls">Times the goal stalled.</param>
/// <param name="StallReasons">Those by reason.</param>
internal sealed record TimelineTotalsBody(
    int Turns,
    IReadOnlyDictionary<string, int> TurnOutcomes,
    int Requests,
    long InputTokens,
    long CachedTokens,
    long CacheWriteTokens,
    long OutputTokens,
    long ReasoningTokens,
    long RequestMs,
    int Retries,
    IReadOnlyDictionary<string, int> RetryCodes,
    int Rebases,
    IReadOnlyDictionary<string, int> RebaseReasons,
    long CacheLostTokens,
    int Compactions,
    int CompactionsAbandoned,
    int GuardBlocks,
    IReadOnlyDictionary<string, int> GuardTools,
    int GoalStalls,
    IReadOnlyDictionary<string, int> StallReasons);
