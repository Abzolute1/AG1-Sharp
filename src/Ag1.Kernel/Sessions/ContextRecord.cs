using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// What a session's events say about its context (design spec §7.12): the recorded messages, the reduction ledger under the
/// current configuration key, the forms in the reduced messages' places, the markers of the last compile, the activated
/// compaction, and a rebase that was journaled and has no compile yet. It changes only by applying accepted events, as the
/// session's record does, so a restart rebuilds it exactly.
/// </summary>
internal sealed class ContextRecord
{
    private readonly Dictionary<long, List<ArtifactRecorded>> _artifacts = [];
    private readonly List<RecordedMessage> _messages = [];
    private readonly Dictionary<long, Rung> _ledger = [];
    private readonly Dictionary<long, Sha256Digest?> _forms = [];
    private readonly Dictionary<long, int> _outputs = [];
    private readonly HashSet<long> _updates = [];
    private int? _responded;
    private bool _keptOverRekey;

    /// <summary>A user message at this position belongs to an existing turn rather than opening another.</summary>
    public bool IsUpdate(long seq) => _updates.Contains(seq);

    /// <summary>
    /// The output tokens the provider counted for the response the answer at <paramref name="messageSeq"/> was worded from, when it reported
    /// them (audit 2026-12-02, V8): what a replayed reasoning block of it costs.
    /// </summary>
    public int? OutputTokens(long messageSeq) => _outputs.TryGetValue(messageSeq, out int output) ? output : null;

    /// <summary>How many messages the conversation held at the last rebase: from there on, fetches of stubbed content are counted (seam for pass 2B).</summary>
    public int RebasedAt { get; private set; }

    /// <summary>The configuration key the session's requests are compiled under; null before the first.</summary>
    public Sha256Digest? Key { get; private set; }

    /// <summary>The reduction ledger under the current key: the rung of every message that is not sent as written.</summary>
    public IReadOnlyDictionary<long, Rung> Ledger => _ledger;

    /// <summary>The messages of the conversation that are recorded, by position.</summary>
    public IReadOnlyList<RecordedMessage> Messages => _messages;

    /// <summary>The markers of the request that was compiled last.</summary>
    public IReadOnlyList<MarkerRecord> Markers { get; private set; } = [];

    /// <summary>
    /// The summary of the latest activated compaction and the last message it covers; null when there is none. It survives a
    /// change of the configuration key (audit 2026-12-02, V9): a summarised message stays summarised.
    /// </summary>
    public (ArtifactId Summary, long CutSeq)? Compaction { get; private set; }

    /// <summary>
    /// The first changed index of a rebase that was journaled on its own, before the compile it was made for: a compaction's
    /// (audit 2026-12-02, V2). Null once a compile followed it.
    /// </summary>
    public int? PendingRebase { get; private set; }

    /// <summary>The archive of what the activated compaction's summary stands for (audit 2026-12-02, X4); null when it named none.</summary>
    public ArtifactId? Trajectory { get; private set; }

    /// <summary>The user's message the activated compaction left verbatim after its summary (audit 2026-12-02, V7); null when none.</summary>
    public long? Pinned { get; private set; }

    /// <summary>The digest of the stored form that stands in a reduced message's place; null when nothing does.</summary>
    public Sha256Digest? FormDigest(long messageSeq) => _forms.GetValueOrDefault(messageSeq);

    /// <summary>The artifacts recorded for the message at <paramref name="messageSeq"/>.</summary>
    public IReadOnlyList<ArtifactRecorded> Artifacts(long messageSeq) => _artifacts.TryGetValue(messageSeq, out List<ArtifactRecorded>? found) ? found : [];

    /// <summary>A compaction was activated: every message up to its cut is at R7 from now on (plan revision 48, C1), as the journal records it.</summary>
    public void Activated(CompactionActivated activated)
    {
        Compaction = (activated.SummaryRef, activated.CutSeq);
        Trajectory = activated.TrajectoryRef;
        Pinned = activated.PinnedSeq;
        Summarise(activated.CutSeq);
    }

    /// <summary>A turn's event: the output tokens of a response, which the answer recorded next in its batch was worded from (V8).</summary>
    /// <summary>The skills loaded in the session (skills of 2026-12-10), which the tail names.</summary>
    public Skills.SkillsInUse Skills { get; } = new();

    public void Observe(EventPayload payload)
    {
        Skills.Observe(payload);
        _responded = payload switch
        {
            TurnModelResponded responded => responded.OutputTokens > 0 ? responded.OutputTokens : null,
            TurnModelRequested or TurnStarted or ContextRecorded { SteeredAfter: not null } => null,
            _ => _responded,
        };
    }

    public void Apply(EventPayload payload)
    {
        switch (payload)
        {
            case ArtifactRecorded { MessageSeq: { } seq } recorded:
                if (!_artifacts.TryGetValue(seq, out List<ArtifactRecorded>? known))
                {
                    _artifacts[seq] = known = [];
                }

                known.Add(recorded);
                break;
            case ContextRecorded recorded:
                _messages.AddRange(recorded.Messages);
                if (recorded.SteeredAfter is not null)
                {
                    _updates.Add(recorded.Messages[0].MessageSeq);
                }

                // The answer of a response is the last message recorded in the batch that records the response.
                if (_responded is { } output && recorded.Messages.Count > 0)
                {
                    _outputs[recorded.Messages[^1].MessageSeq] = output;
                }

                break;

            case ContextReduced reduced:
                foreach (ReducedMessage entry in reduced.Entries)
                {
                    _ledger[entry.MessageSeq] = entry.Rung;
                    _forms[entry.MessageSeq] = entry.StubDigest;
                }

                break;
            case ContextRebased rebased:
                Rebased(rebased);
                break;
            case ContextCompiled { Compile: { } report, Parts: { } parts }:
                Key ??= report.Key;
                Markers = parts.Markers;
                PendingRebase = null;
                if (_keptOverRekey && !parts.Markers.Any(static marker => marker.Kind == MarkerKind.Summary))
                {
                    // Written by a build that threw a compaction away with the key: its requests showed every message again.
                    Forget();
                }

                _keptOverRekey = false;
                break;
            default:
                break;
        }
    }

    private void Rebased(ContextRebased rebased)
    {
        PendingRebase = Math.Min(PendingRebase ?? int.MaxValue, rebased.FirstChangedIndex);
        RebasedAt = _messages.Count;
        if (rebased.Key is not { } key)
        {
            return;
        }

        // A changed key starts the ledger again (§7.12.6 rule 3). The forms stay stored; they are found again by their digests.
        // An activated compaction is kept: its messages stay at R7 under the new key and its summary stands for them (V9).
        // Where this begins: the compile of the new key names the summary marker. A journal of an earlier build, whose compile
        // names none, threw the compaction away there, and is read so.
        _ledger.Clear();
        _forms.Clear();
        Markers = [];
        Key = key;
        if (Compaction is { } kept)
        {
            Summarise(kept.CutSeq);
            _keptOverRekey = true;
        }
    }

    private void Forget()
    {
        foreach (long message in _ledger.Where(static entry => entry.Value == Rung.Summarised).Select(static entry => entry.Key).ToArray())
        {
            _ledger.Remove(message);
            _forms.Remove(message);
        }

        Compaction = null;
        Pinned = null;
    }

    private void Summarise(long cut)
    {
        for (long message = 1; message <= cut; message++)
        {
            if (message != Pinned && _ledger.GetValueOrDefault(message) < Rung.Summarised)
            {
                _ledger[message] = Rung.Summarised;
                _forms[message] = null;
            }
        }
    }
}
