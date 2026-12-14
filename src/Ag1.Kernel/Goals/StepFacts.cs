namespace Ag1.Kernel.Goals;

/// <summary>
/// What a <c>todo</c> call that marks plan steps done is judged by (2026-12-10), found before it runs: the digest of each file those
/// steps produce now, null for one that does not exist, and for each step the names it should export that none of its code files
/// export. Null digests as a whole when they could not be read.
/// </summary>
/// <param name="Digests">Each product's digest now; null when the files could not be read.</param>
/// <param name="Unexported">For each step, the names none of its code files export.</param>
internal sealed record StepFacts(IReadOnlyDictionary<string, string?>? Digests, IReadOnlyDictionary<string, IReadOnlyList<string>> Unexported);
