using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>What one compile did, recorded with <c>context.compiled</c> (design spec §7.12.7).</summary>
/// <param name="TokensBefore">The history's estimated tokens with the ledger as it was given.</param>
/// <param name="TokensAfter">The history's estimated tokens as projected.</param>
/// <param name="Target">The working target <c>T</c>.</param>
/// <param name="LowWater">The low-water mark <c>L</c>.</param>
/// <param name="FixedTokens">The fixed cost <c>F</c>.</param>
/// <param name="ProtectedMessages">How many messages the protected window and the leases kept from reduction.</param>
/// <param name="LeasedTokens">The tokens of the leased results and their calls that were kept protected.</param>
/// <param name="ResidentStubTokens">The tokens of the stubs in the projection.</param>
/// <param name="OverTargetTokens">
/// By how much <c>F</c>, the history and the correction still exceed <c>T</c>, as the target measures them (<see cref="TargetTokens"/>); above
/// zero only when what remains is protected (CV-4).
/// </param>
/// <param name="UnchangedPrefix">How many of the admitted messages are projected exactly as before.</param>
/// <param name="Rebase">Whether a message that an earlier request had sent is now projected differently.</param>
/// <param name="FirstChangedIndex">The index of the first admitted message that changed; -1 when none did.</param>
/// <param name="ReducedTo">How many messages this compile moved to each rung.</param>
/// <param name="AtRung">How many messages of the branch stand at each rung above verbatim after this compile.</param>
internal sealed record CompileStats(
    int TokensBefore,
    int TokensAfter,
    int Target,
    int LowWater,
    int FixedTokens,
    int ProtectedMessages,
    int LeasedTokens,
    int ResidentStubTokens,
    int OverTargetTokens,
    int UnchangedPrefix,
    bool Rebase,
    int FirstChangedIndex,
    IReadOnlyDictionary<Rung, int> ReducedTo,
    IReadOnlyDictionary<Rung, int> AtRung)
{
    /// <summary>The estimated tokens of the protected messages as projected: what no rung below R7 can take away (V4).</summary>
    public int ProtectedTokens { get; init; }

    /// <summary>
    /// What the estimate of the whole request was corrected by (audit 2026-12-02, V13): what the provider counted for the last answered
    /// request less this build's estimate of it, while the projection only grew since; after a rebase only a correction upwards stands.
    /// </summary>
    public long Correction { get; init; }

    /// <summary>The tokens in view: the estimate of the whole request, the fixed cost and the correction included (seam for pass 2B).</summary>
    public long InView => FixedTokens + TokensAfter + Correction;

    /// <summary>
    /// The estimated tokens of what the history holds outside the view: for every message not sent as written, what it would cost as
    /// written less what stands in its place (seam for pass 2B).
    /// </summary>
    public long OutsideView { get; init; }

    /// <summary>
    /// How many times, since the last prompt, the model read back with <c>artifact</c> the artifact of a result that is a stub or less in
    /// this projection, other than one shaped when it arrived, or searched the store (context pass 2B): what tells Auto the view is too lean.
    /// </summary>
    public int FetchedBack { get; init; }

    /// <summary>The tokens of the tool results in the projection, whole or as stubs (context pass 2B); the rest of the history is messages and markers.</summary>
    public int ResultTokens { get; init; }

    /// <summary>For a rebase: the tokens, as the ledger had them, of the sent messages from the first change on, which the provider reads again uncached.</summary>
    public long CacheLostTokens { get; init; }

    /// <summary>How many results and payloads the projection shows reduced, each of which the model can read back by its artifact.</summary>
    public int Retrievable { get; init; }

    /// <summary>
    /// The UTF-16 units of the live state as the wire writes it after this projection, which <see cref="FixedTokens"/> counts, on a wire
    /// that writes it as what changed (<see cref="CompileOptions.Live"/>); null where <see cref="FixedTokens"/> counts it whole.
    /// </summary>
    public int? LiveUnits { get; init; }

    /// <summary>Why the compile is a rebase, as far as the compile itself can tell; <see cref="RebaseReason.None"/> when it is none.</summary>
    public RebaseReason Reason => Rebase ? RebaseReason.Pressure : RebaseReason.None;

    /// <summary>
    /// What of <see cref="InView"/> the target and the low-water mark do not measure (<see cref="CompileOptions.StatesOffTarget"/>): the states
    /// kept in place, and the live state as written less the live state whole; 0 where the target measures the whole request.
    /// </summary>
    public long OffTarget { get; init; }

    /// <summary>What of the request the target and the low-water mark measure: <see cref="InView"/> less <see cref="OffTarget"/>.</summary>
    public long TargetTokens => InView - OffTarget;

    /// <summary>How much room is left under the target.</summary>
    public int Headroom => (int)Math.Max(0, Target - TargetTokens);
}
