using Ag1.Contracts.Events;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Verification;

/// <summary>
/// A verifier kind's word, as a <c>check</c> and a definition name it (<see cref="VerifierKinds"/>), and its value in the journal's records
/// (<see cref="VerifierKind"/>): the one place the Kernel maps between them, so that a new kind is added here once.
/// </summary>
internal static class KindWords
{
    /// <summary>The journal's value of <paramref name="kind"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is no kind.</exception>
    public static VerifierKind Of(string kind) => kind switch
    {
        VerifierKinds.Build => VerifierKind.Build,
        VerifierKinds.Test => VerifierKind.Test,
        VerifierKinds.Strength => VerifierKind.Strength,
        VerifierKinds.Review => VerifierKind.Review,
        _ => throw new ArgumentException($"'{kind}' is not a verifier kind.", nameof(kind)),
    };

    /// <summary>The word of <paramref name="kind"/>, as the model writes it in a <c>check</c>.</summary>
    /// <exception cref="ArgumentException"><paramref name="kind"/> is <see cref="VerifierKind.None"/>.</exception>
    public static string Word(VerifierKind kind) => kind switch
    {
        VerifierKind.Build => VerifierKinds.Build,
        VerifierKind.Test => VerifierKinds.Test,
        VerifierKind.Strength => VerifierKinds.Strength,
        VerifierKind.Review => VerifierKinds.Review,
        _ => throw new ArgumentException($"{kind} is not a verifier kind.", nameof(kind)),
    };
}
