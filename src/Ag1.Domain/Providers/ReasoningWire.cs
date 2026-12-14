namespace Ag1.Domain.Providers;

/// <summary>
/// How a model's reasoning is asked for and carried back on the wire its profile speaks (provider setup of 2026-12-03), as the
/// shipped catalog states it. A profile without one keeps the behaviour its protocol always had; a profile with
/// <see cref="Silent"/> sends no reasoning member at all, which is what a model the catalog does not know gets.
/// </summary>
/// <param name="EffortPath">
/// The request member that carries the level, dotted for a nested one (<c>reasoning_effort</c>, <c>output_config.effort</c>,
/// <c>generationConfig.thinkingConfig.thinkingLevel</c>); null
/// when no reasoning member may be sent.
/// </param>
/// <param name="Levels">The level words the model accepts there, lowest first; a level outside them is never sent.</param>
/// <param name="Replay">What of an earlier answer's reasoning must be sent back with the history.</param>
/// <param name="OffWord">
/// The word the model takes for no reasoning when it is not <c>none</c>, such as Qwen 4's <c>off</c> (2026-12-04): the level <c>none</c>
/// is then sent as this word; null when <c>none</c> is sent as it is.
/// </param>
/// <param name="OffSampling">
/// The sampling a request that sends <c>none</c> also carries, for a model whose card gives other values for its no-reasoning mode
/// (Qwen 4, 2026-12-04, D-P8-94); null, and for every other level, when a request carries no sampling.
/// </param>
public sealed record ReasoningWire(string? EffortPath, IReadOnlyList<string> Levels, ReasoningReplay Replay = ReasoningReplay.None, string? OffWord = null, WireSampling? OffSampling = null)
{
    /// <summary>The longest member path.</summary>
    public const int MaxPath = 64;

    /// <summary>Nothing about reasoning is sent, and nothing is sent back.</summary>
    public static ReasoningWire Silent { get; } = new(null, []);

    /// <summary>Whether <paramref name="level"/> may be sent.</summary>
    public bool Sends(string? level) => EffortPath is not null && level is not null && Levels.Contains(level, StringComparer.Ordinal);

    /// <summary>The word the wire carries for <paramref name="level"/>: <see cref="OffWord"/> for <c>none</c> when it has one, else the level.</summary>
    public string WireWord(string level) => OffWord is { } off && string.Equals(level, "none", StringComparison.Ordinal) ? off : level;

    /// <summary>The sampling a request that sends <paramref name="level"/> carries: <see cref="OffSampling"/> for a <c>none</c> it sends, else null.</summary>
    public WireSampling? SamplingFor(string? level) => OffSampling is { } sampling && string.Equals(level, "none", StringComparison.Ordinal) && Sends(level) ? sampling : null;

    /// <inheritdoc />
    public bool Equals(ReasoningWire? other) =>
        other is not null && string.Equals(EffortPath, other.EffortPath, StringComparison.Ordinal) && Replay == other.Replay && string.Equals(OffWord, other.OffWord, StringComparison.Ordinal)
        && Equals(OffSampling, other.OffSampling) && Levels.SequenceEqual(other.Levels, StringComparer.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(EffortPath, StringComparer.Ordinal);
        hash.Add(Replay);
        hash.Add(OffWord, StringComparer.Ordinal);
        hash.Add(OffSampling);
        foreach (string level in Levels)
        {
            hash.Add(level, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    /// <summary>The first thing wrong with it, or null.</summary>
    public string? Check()
    {
        if (EffortPath is { } path && (path.Length is 0 or > MaxPath || path.Split('.').Any(static part => part.Length == 0 || !part.All(static c => char.IsAsciiLetter(c) || c == '_'))))
        {
            return "its reasoning member is letters and '_', in parts joined by '.'";
        }

        if (!Enum.IsDefined(Replay))
        {
            return "its reasoning replay is not one of those defined";
        }

        if (OffWord is { } word && (word.Length is 0 or > 16 || !word.All(char.IsAsciiLetterLower)))
        {
            return "its word for no reasoning is 1 to 16 lower-case letters";
        }

        if (OffSampling?.Check() is { } sampling)
        {
            return sampling;
        }

        return Levels.Any(static level => level.Length is 0 or > 16 || !level.All(char.IsAsciiLetterLower)) || Levels.Distinct(StringComparer.Ordinal).Count() != Levels.Count
            ? "its reasoning levels are distinct words of 1 to 16 lower-case letters"
            : null;
    }
}
