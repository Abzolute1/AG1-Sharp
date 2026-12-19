using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// The session's repetition guard as its journal events state it (P4.4 contract 12; plan revision 47,
/// design notes B12 to B15; schema 6, D7): every observation and block, and what a
/// successful mutation cleared, with the journal's own rule for a block.
/// </summary>
internal sealed class GuardRecord
{
    /// <summary>How many of the latest observations a block looks at: the journal's.</summary>
    public const int Records = 64;

    /// <summary>How old an observation a block still counts: the journal's.</summary>
    public static readonly TimeSpan Freshness = TimeSpan.FromSeconds(120);

    private readonly List<Entry> _entries = [];

    /// <summary>Applies one guard event, appended at <paramref name="occurredUtc"/>.</summary>
    public void Apply(EventPayload payload, DateTimeOffset occurredUtc)
    {
        switch (payload)
        {
            case GuardObserved observed:
                _entries.Add(new Entry(observed.Tool, observed.ArgsDigest, observed.TargetRevision, observed.ResultDigest, occurredUtc, Blocked: false));
                break;
            case GuardBlocked blocked:
                _entries.Add(new Entry(blocked.Tool, blocked.ArgsDigest, blocked.TargetRevision, Result: null, occurredUtc, Blocked: true));
                break;
            case GuardCleared cleared:
                foreach (Entry entry in _entries.Where(entry => entry.Target == cleared.TargetRevision))
                {
                    entry.Cleared = true;
                }

                break;
        }
    }

    /// <summary>
    /// Exactly the journal's rule (D7): whether the latest <see cref="Records"/> observations that were not cleared,
    /// within <see cref="Freshness"/> of <paramref name="now"/>, hold this call twice with the same result.
    /// </summary>
    public bool SeenTwice(string tool, Sha256Digest args, Sha256Digest target, DateTimeOffset now)
    {
        DateTimeOffset since = now - GuardObserved.WindowFor(tool, Freshness);
        return _entries
            .Where(static entry => !entry.Blocked && !entry.Cleared)
            .Reverse()
            .Take(Records)
            .Where(entry => entry.ObservedUtc >= since && string.Equals(entry.Tool, tool, StringComparison.Ordinal) && entry.Args == args && entry.Target == target)
            .GroupBy(static entry => entry.Result)
            .Any(static results => results.Count() >= 2);
    }

    /// <summary>
    /// Exactly the journal's count of live blocks (audit of 2026-12-02, G11): of the latest <see cref="Records"/> blocks,
    /// those not cleared and within <see cref="Freshness"/> of <paramref name="now"/>. A block decays as the work moves
    /// on: a successful change of its target clears it, and time and later calls age it out, so that only a repetition
    /// the model keeps returning to stalls a goal.
    /// </summary>
    public int LiveBlocks(DateTimeOffset now)
    {
        DateTimeOffset since = now - Freshness;
        return _entries.Where(static entry => entry.Blocked).Reverse().Take(Records).Count(entry => !entry.Cleared && entry.ObservedUtc >= since);
    }

    /// <summary>The workspace's revision, a call without a file target's target, as last read under <paramref name="key"/>; null when not under it.</summary>
    public Sha256Digest? WorkspaceTarget(string key) => _workspaceTarget is { } known && string.Equals(known.Key, key, StringComparison.Ordinal) ? known.Revision : null;

    /// <summary>Keeps the workspace's revision read under <paramref name="key"/>, so that the calls of one request read it once (G11).</summary>
    public void RememberWorkspaceTarget(string key, Sha256Digest revision) => _workspaceTarget = (key, revision);

    private (string Key, Sha256Digest Revision)? _workspaceTarget;

    private sealed record Entry(string Tool, Sha256Digest Args, Sha256Digest? Target, Sha256Digest? Result, DateTimeOffset ObservedUtc, bool Blocked)
    {
        public bool Cleared { get; set; }
    }
}
