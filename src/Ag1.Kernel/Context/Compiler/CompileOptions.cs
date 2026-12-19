using Ag1.Contracts.Events;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>What one compile is given besides the branch and the ledger (design spec §7.12.2).</summary>
/// <param name="Budget">The budget values.</param>
/// <param name="FixedTokens">The fixed cost <c>F</c>: the estimated tokens of the stable head and of this request's tail.</param>
/// <param name="Boundary">The session's envelope boundary; every stub and marker is wrapped with it.</param>
/// <param name="Admitted">
/// How many messages, from the start of the branch, an earlier request with the same configuration key has
/// already sent. Below pressure none of them changes (CV-1); under pressure the newest are reduced first, so
/// that the first change comes as late as possible.
/// </param>
/// <param name="Canonical">
/// Whether the configuration key has changed, so that no earlier request's bytes can be kept anyway: then
/// every message that may be reduced to a stub is, whatever the pressure.
/// </param>
/// <param name="Store">
/// The forms of this session's messages that exist already. A form in it is returned as it is; null for a
/// compile that knows of none and words every form anew.
/// </param>
/// <param name="Renderer">What words a form that does not exist yet; null for this build's own wording.</param>
/// <param name="Summary">The summary of the session's activated compaction, which stands for the messages at R7; null when there is none.</param>
/// <param name="Counter">
/// What a message costs on the wire the request goes out on (audit 2026-12-02, V8); null for a count of everything a message holds,
/// which is never below what either wire sends.
/// </param>
/// <param name="ChangedFrom">
/// The first index of the projection whose bytes a rebase journaled before this compile changed, a compaction's; null when none did.
/// Every answer from there on loses its reasoning (V6).
/// </param>
internal sealed record CompileOptions(
    ContextBudget Budget,
    int FixedTokens,
    string Boundary,
    int Admitted = 0,
    bool Canonical = false,
    FormStore? Store = null,
    IFormRenderer? Renderer = null,
    CompactionSummary? Summary = null,
    WireCounter? Counter = null,
    int? ChangedFrom = null)
{
    /// <summary>Original message bytes for an archive made when the session is first restored.</summary>
    public Recorded.RestoredLines? Restored { get; init; }

    /// <summary>What words a new form.</summary>
    public IFormRenderer Forms => Renderer ?? FormRenderer.Default;

    /// <summary>What a message costs.</summary>
    public WireCounter Wire => Counter ?? NeutralCounter.Instance;

    /// <summary>
    /// The markers of the request compiled last under this key (audit 2026-12-02, V16): a pruned stretch keeps the marker it was given
    /// for as long as it stands, so that its text is worded once and never changes at the place it stands. Empty when there were none.
    /// </summary>
    public IReadOnlyList<MarkerRecord> Markers { get; init; } = [];

    /// <summary>
    /// What the provider counted for the last answered request under this key, less what this build estimated for it, when no rebase came
    /// after it (audit 2026-12-02, V13): while the projection only grows, the estimate is that count plus the estimate of what changed.
    /// 0 when there is no count to anchor to.
    /// </summary>
    public long Correction { get; init; }

    /// <summary>
    /// Whether the provider requires every earlier answer's reasoning back (provider setup of 2026-12-03): then no answer the projection
    /// shows loses its reasoning — R3 is not used, a rebase keeps it (it is neither signed nor bound to a prefix there), and a round whose
    /// answer would stay as text without its reasoning is not pruned.
    /// </summary>
    public bool KeepsReasoning { get; init; }

    /// <summary>
    /// What the compile may do to what earlier requests sent, as the rewrite scheduler decided (context pass 2B): append only within a turn,
    /// a rewrite at a prompt boundary or for the guard, a free one on a cold cache. <see cref="Working.RewritePermit.Always"/> when nothing
    /// scheduled the compile: then, as before the scheduler, any compile over its target reduces.
    /// </summary>
    public Working.RewritePermit Permit { get; init; }

    /// <summary>
    /// The trigger of R7, when the turn asks for the results that arrived since the last request to be set aside, largest first, until the
    /// request is under it (the live campaign of 2026-12-04); <see cref="int.MaxValue"/> otherwise.
    /// </summary>
    public long ArrivalLine { get; init; } = int.MaxValue;

    /// <summary>
    /// Whether, under <see cref="ArrivalLine"/>, every whole result of the view may be set aside, not only what arrived since the last request
    /// (row D-P8-96): the last resort before the turn would end with <c>AG1-CTX-001</c>.
    /// </summary>
    public bool SetAsideAll { get; init; }

    /// <summary>
    /// The live state, on a wire that writes it as what changed since the state before it (<see cref="WireCounter.WritesChangedLines"/>):
    /// then <see cref="FixedTokens"/> counts it whole, as the most it can cost, and the compile counts it as the wire writes it after the
    /// projection it leaves. Null elsewhere: <see cref="FixedTokens"/> stands as given.
    /// </summary>
    public LiveState? Live { get; init; }

    /// <summary>
    /// Whether the harness states the wire keeps in place stand outside the working target (2026-12-11): on a wire that keeps every state
    /// where it was sent (<see cref="WireCounter.WritesChangedLines"/>) the target and its low-water mark are measured against the history
    /// that is not states, with the live state counted whole, exactly as on the wire that sends the live state only. The target bounds how
    /// much conversation the model is asked to hold; the states kept for the server's cache are the harness's bookkeeping. They still count
    /// in full against <see cref="Room"/>, in <see cref="CompileStats.InView"/> and in what the owner is shown.
    /// </summary>
    public bool StatesOffTarget => Wire.WritesChangedLines;

    /// <summary>
    /// Where <see cref="StatesOffTarget"/>: the most the whole request, states included, may be estimated at to fit the window with the
    /// output floor and the margin (the request gate's rule); the ladder reduces under it too, down to it less one rewrite's step
    /// (<c>T - L</c>), where the target and the states together would not fit. <see cref="long.MaxValue"/> elsewhere: there the target is
    /// never above it.
    /// </summary>
    public long Room { get; init; } = long.MaxValue;
}
