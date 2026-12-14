namespace Ag1.Cli.Commands;

/// <summary>
/// One entry of a timeline: the event it comes from, its time, its kind (one of <see cref="TimelineKinds"/>), its line of text, and the
/// figures of its kind; a member that does not belong to its kind is absent.
/// </summary>
/// <param name="Seq">The journal sequence number of its event.</param>
/// <param name="AtUtc">The journal time of its event.</param>
/// <param name="OffsetMs">Milliseconds since the timeline's first entry.</param>
/// <param name="Kind">One of <see cref="TimelineKinds"/>.</param>
/// <param name="Text">The entry in words, as the text output prints it after its time.</param>
internal sealed record TimelineEntryBody(long Seq, DateTimeOffset AtUtc, long OffsetMs, string Kind, string Text)
{
    /// <summary>The turn it belongs to, <c>trn_...</c>.</summary>
    public string? TurnId { get; init; }

    /// <summary>That turn's number in the session, from 1.</summary>
    public int? Turn { get; init; }

    /// <summary>The model request's number within its turn, from 1.</summary>
    public int? Request { get; init; }

    /// <summary>A request entry's number across the session, from 1, in the order the answers came.</summary>
    public int? Number { get; init; }

    /// <summary>A request's time from its send to its answer, retries included; a turn's from its start to its end.</summary>
    public long? DurationMs { get; init; }

    /// <summary>A started turn's number among the goal's turns; absent for an owner's prompt.</summary>
    public int? GoalTurn { get; init; }

    /// <summary>An ended turn's outcome in camel case: <c>endTurn</c>, <c>maxTokens</c>, <c>refusal</c>, <c>cancelled</c>, <c>requestLimit</c>, <c>failed</c> or <c>interrupted</c>.</summary>
    public string? Outcome { get; init; }

    /// <summary>An ended turn's answered requests.</summary>
    public int? Requests { get; init; }

    /// <summary>A request's input tokens as the provider counted them, those read from its cache included.</summary>
    public long? InputTokens { get; init; }

    /// <summary>The part of <see cref="InputTokens"/> read from the provider's cache.</summary>
    public long? CachedTokens { get; init; }

    /// <summary>The input tokens written to the provider's cache, as the cost meter recorded them; absent when it recorded none.</summary>
    public long? CacheWriteTokens { get; init; }

    /// <summary>The input tokens neither read from nor written to the cache, as the cost meter recorded them; absent when it recorded none.</summary>
    public long? FreshInputTokens { get; init; }

    /// <summary>A request's output tokens, reasoning included.</summary>
    public long? OutputTokens { get; init; }

    /// <summary>The part of <see cref="OutputTokens"/> that was reasoning, as the cost meter recorded it; absent when it recorded none.</summary>
    public long? ReasoningTokens { get; init; }

    /// <summary>Why a request's answer ended, in camel case: <c>endTurn</c>, <c>toolUse</c>, <c>maxTokens</c>, ...</summary>
    public string? Stop { get; init; }

    /// <summary>A retry's attempt about to be made, 2 to 4.</summary>
    public int? Attempt { get; init; }

    /// <summary>A retry's wait before that attempt.</summary>
    public int? DelayMs { get; init; }

    /// <summary>The class of the failure a retry follows, in camel case.</summary>
    public string? ErrorClass { get; init; }

    /// <summary>The code of the failure a retry follows, <c>AG1-...</c>.</summary>
    public string? Code { get; init; }

    /// <summary>
    /// Why, in camel case where the journal names a reason: a rebase's (<c>pressure</c>, <c>configurationChanged</c>, ...), a stall's
    /// (<c>noProgress</c>, <c>repetition</c>, <c>budgetExhausted</c>, <c>usageUnresolved</c>), a review's (comma-separated), a refused
    /// completion's, a suspension's; the owner's or the Host's words for an abandoned goal or compaction or a rejected plan.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>A rebase's estimated history tokens before it.</summary>
    public long? TokensBefore { get; init; }

    /// <summary>A rebase's estimated history tokens after it.</summary>
    public long? TokensAfter { get; init; }

    /// <summary>A rebase's estimate of the tokens the provider reads again without its cache; absent when no scheduler decided it.</summary>
    public long? CacheLostTokens { get; init; }

    /// <summary>The tool of a call the repetition guard blocked.</summary>
    public string? Tool { get; init; }

    /// <summary>A compaction's id, <c>cpt_...</c>.</summary>
    public string? CompactionId { get; init; }
}
