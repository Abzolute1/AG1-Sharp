namespace Ag1.Contracts.Model;

/// <summary>
/// The words of the reasoning efforts (audit 2026-12-02, P11), as a provider profile, <c>model.set</c>, the command line and the
/// requests spell them: <c>low</c>, <c>medium</c>, <c>high</c>, <c>xhigh</c> and <c>max</c>, which every effort wire takes, and
/// <c>none</c> and <c>minimal</c>, which only some models take (native adapters of 2026-12-03).
/// </summary>
public static class ModelEffortWords
{
    /// <summary>The five words every effort wire takes, lowest effort first: the levels of a profile the catalog does not know.</summary>
    public static IReadOnlyList<string> All { get; } = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>Every word, lowest effort first: <see cref="All"/> with <c>none</c> and <c>minimal</c> before it.</summary>
    public static IReadOnlyList<string> Every { get; } = ["none", "minimal", "low", "medium", "high", "xhigh", "max"];

    /// <summary>The word of <paramref name="effort"/>; null for <see cref="ModelEffort.None"/>, the provider's own default.</summary>
    public static string? Word(ModelEffort effort) => effort switch
    {
        ModelEffort.Off => "none",
        ModelEffort.Minimal => "minimal",
        ModelEffort.Low => "low",
        ModelEffort.Medium => "medium",
        ModelEffort.High => "high",
        ModelEffort.XHigh => "xhigh",
        ModelEffort.Max => "max",
        _ => null,
    };

    /// <summary>The effort <paramref name="word"/> names, one of <see cref="Every"/>; false for any other word.</summary>
    public static bool TryParse(string? word, out ModelEffort effort)
    {
        effort = word switch
        {
            "none" => ModelEffort.Off,
            "minimal" => ModelEffort.Minimal,
            "low" => ModelEffort.Low,
            "medium" => ModelEffort.Medium,
            "high" => ModelEffort.High,
            "xhigh" => ModelEffort.XHigh,
            "max" => ModelEffort.Max,
            _ => ModelEffort.None,
        };
        return effort != ModelEffort.None;
    }
}
