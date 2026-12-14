namespace Ag1.LiveSmoke;

/// <summary>
/// The usage one response reported, as the Messages API names its fields: <c>input_tokens</c> (the uncached remainder only),
/// <c>output_tokens</c>, <c>cache_creation_input_tokens</c> and <c>cache_read_input_tokens</c>, with the split of the cache write by
/// lifetime (<c>cache_creation.ephemeral_5m_input_tokens</c> and <c>ephemeral_1h_input_tokens</c>) when the response gives it.
/// </summary>
/// <param name="Input">Uncached input tokens.</param>
/// <param name="Output">Output tokens.</param>
/// <param name="CacheCreation">Input tokens written to the cache.</param>
/// <param name="CacheRead">Input tokens read from the cache.</param>
/// <param name="Ephemeral5m">Of the cache write, the tokens with the 5-minute lifetime; null when not reported.</param>
/// <param name="Ephemeral1h">Of the cache write, the tokens with the 1-hour lifetime; null when not reported.</param>
internal sealed record UsageFigures(long Input, long Output, long CacheCreation, long CacheRead, long? Ephemeral5m = null, long? Ephemeral1h = null)
{
    /// <summary>No usage.</summary>
    public static UsageFigures None { get; } = new(0, 0, 0, 0);

    /// <summary>The whole prompt: uncached, written and read.</summary>
    public long Prompt => Input + CacheCreation + CacheRead;

    /// <summary>
    /// These figures merged with later ones of the same response: the API's figures are cumulative, so each field keeps the larger
    /// value, and a field the later figures do not carry keeps this one's.
    /// </summary>
    public UsageFigures Merge(UsageFigures later) => new(
        Math.Max(Input, later.Input),
        Math.Max(Output, later.Output),
        Math.Max(CacheCreation, later.CacheCreation),
        Math.Max(CacheRead, later.CacheRead),
        later.Ephemeral5m ?? Ephemeral5m,
        later.Ephemeral1h ?? Ephemeral1h);
}
