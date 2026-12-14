using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>
/// What a replay knows of a session's activated compaction (audit 2026-12-02, V2 and V9): every message up to its cut projects
/// to nothing, under the key it was activated in and, from this build on, under every later key. Where the later keys begin to
/// keep it is decided by the journal itself: the first compile under a new key names the summary marker exactly when it kept
/// the compaction. A journal of an earlier build, whose compile names none, showed every message again there, and is replayed so.
/// </summary>
internal sealed class SummarisedMessages(Dictionary<long, Sha256Digest?> forms)
{
    private readonly HashSet<long> _kept = [];
    private long? _cut;
    private long? _pinned;

    /// <summary>A compaction covering messages 1 to <paramref name="cut"/> was activated.</summary>
    public void Activated(long cut, long? pinned)
    {
        _cut = cut;
        _pinned = pinned;
        Summarise(cut);
        _kept.Clear();
    }

    /// <summary>The key changed and the ledger starts again: the compaction is kept, until the compile shows otherwise.</summary>
    public void Rekeyed()
    {
        if (_cut is { } cut)
        {
            Summarise(cut);
            _kept.UnionWith(Enumerable.Range(1, (int)cut).Select(static seq => (long)seq).Where(seq => seq != _pinned));
        }
    }

    /// <summary>A message got a ledger entry of its own: it is no longer one the compaction alone accounts for.</summary>
    public void Reduced(long seq) => _kept.Remove(seq);

    /// <summary>A request was compiled: a first compile under a new key that names no summary marker threw the compaction away.</summary>
    public void Compiled(RequestParts? parts)
    {
        if (_kept.Count > 0 && parts is { } named && !named.Markers.Any(static marker => marker.Kind == MarkerKind.Summary))
        {
            foreach (long seq in _kept)
            {
                forms.Remove(seq);
            }

            _cut = null;
        }

        _kept.Clear();
    }

    private void Summarise(long cut)
    {
        for (long seq = 1; seq <= cut; seq++)
        {
            if (seq == _pinned)
            {
                forms.Remove(seq);
                continue;
            }

            forms[seq] = null;
        }
    }
}
