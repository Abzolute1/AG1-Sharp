namespace Ag1.Domain.Tools;

/// <summary>
/// The kinds of a verifier's command, as a <c>check</c> names them and a definition's id ends (<c>&lt;profile&gt;.&lt;kind&gt;</c>): the words
/// every layer shares. <see cref="Build"/> and <see cref="Test"/> run the profile's own commands; <see cref="Strength"/> (2026-12-10, the
/// rigorous goal) runs the profile's test command in a copy of the project, once unchanged and once for each small change of its sources,
/// and passes only when the tests noticed enough of the changes. <see cref="Review"/> (2026-12-10) is no profile's command: it is one verifier
/// of its own, an independent review of the goal's work by a reviewer the Kernel runs. A kind in <see cref="RigorousOnly"/> is pinned only by a goal started as
/// rigorous; any other kind is pinned by every goal whose workspace has it. A new kind is added here, to the contracts' <c>VerifierKind</c>
/// and to the journal's receipts table, and the places that name kinds read these lists.
/// </summary>
public static class VerifierKinds
{
    /// <summary>The profile's build command.</summary>
    public const string Build = "build";

    /// <summary>The profile's test command.</summary>
    public const string Test = "test";

    /// <summary>The test command shown to notice changes of the sources it tests.</summary>
    public const string Strength = "strength";

    /// <summary>The independent review of the goal's work; its verifier's id and its profile are this word too.</summary>
    public const string Review = "review";

    /// <summary>Every kind, in the order a goal's verifiers are listed.</summary>
    public static IReadOnlyList<string> All { get; } = [Build, Test, Strength, Review];

    /// <summary>
    /// The kinds only a rigorous goal pins; never part of what an ordinary goal or a check outside a goal is judged by. Each is a rigorous
    /// kind: three failed receipts of one of them since the goal's start or the owner's last return let a completion put them to the owner.
    /// </summary>
    public static IReadOnlyList<string> RigorousOnly { get; } = [Strength, Review];

    /// <summary>Whether <paramref name="kind"/> is pinned only by a rigorous goal.</summary>
    public static bool IsRigorousOnly(string kind) => RigorousOnly.Contains(kind, StringComparer.Ordinal);
}
