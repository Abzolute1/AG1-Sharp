using System.Globalization;
using System.Text.Json;

namespace Ag1.LiveSmoke;

/// <summary>
/// Puts a session's own requests beside the journal's compiles of them, and judges the history the harness rewrote. Every request of
/// a session is compiled once and journaled as <c>context.compiled</c> with its <c>turnId</c> and <c>request</c> number before it is
/// sent (a compaction's own summary request is not); the <c>context.reduced</c> and <c>context.rebased</c> of that request carry the
/// same pair, and a compaction's <c>context.rebased</c> (reason <c>CompactionActivated</c>) comes before the compile it applies to. So
/// the n-th <c>context.compiled</c> of the stream is the n-th main request the gate saw for that session.
/// </summary>
internal static class RewriteCheck
{
    /// <summary>The request each <c>context.compiled</c> of <paramref name="stream"/> stands for, in order, with its key.</summary>
    public static IReadOnlyList<(string Key, long Seq, Exchange? Request)> Align(JournalView view, string stream, IReadOnlyList<Exchange> mains)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(mains);
        return [.. view.Of(stream, "context.compiled").Select((compiled, index) => (Key(compiled.Payload), compiled.Seq, index < mains.Count ? mains[index] : null))];
    }

    /// <summary>The key of a payload that names a turn's request: <c>turnId#request</c>.</summary>
    public static string Key(JsonElement payload) =>
        (JournalView.Text(payload, "turnId") ?? "?") + "#" + (JournalView.Number(payload, "request")?.ToString(CultureInfo.InvariantCulture) ?? "?");

    /// <summary>
    /// Fails for each request whose response reported a thinking block dropped or mismatched that the harness did not predict with a
    /// journaled rebase of that request (its own, or a compaction's since the request before it), and the evidence of each rebase.
    /// </summary>
    public static (List<string> Fails, List<string> Evidence) Judge(JournalView view, string stream, IReadOnlyList<Exchange> mains)
    {
        ArgumentNullException.ThrowIfNull(view);
        var fails = new List<string>();
        var evidence = new List<string>();
        IReadOnlyList<(string Key, long Seq, Exchange? Request)> aligned = Align(view, stream, mains);
        if (aligned.Count != mains.Count)
        {
            evidence.Add(string.Create(CultureInfo.InvariantCulture, $"the journal compiled {aligned.Count} requests of this session and the gate saw {mains.Count}; they are matched in order as far as both go"));
        }

        var rebases = view.Of(stream, "context.rebased").Select(static one => (Key: Key(one.Payload), one.Seq, Reason: JournalView.Text(one.Payload, "reason") ?? "?", First: JournalView.Number(one.Payload, "firstChangedIndex"))).ToList();
        evidence.AddRange(rebases.Select(static one => string.Create(CultureInfo.InvariantCulture, $"context.rebased {one.Reason} at message {one.First?.ToString(CultureInfo.InvariantCulture) ?? "?"} for {one.Key}")));
        for (int index = 0; index < aligned.Count; index++)
        {
            (string key, long seq, Exchange? request) = aligned[index];
            if (request is null || !request.Transformations.Exists(static entry => entry.Invalidates))
            {
                continue;
            }

            long since = index == 0 ? 0 : aligned[index - 1].Seq;
            bool predicted = rebases.Exists(one => string.Equals(one.Key, key, StringComparison.Ordinal) || (one.Seq > since && one.Seq < seq && string.Equals(one.Reason, "CompactionActivated", StringComparison.Ordinal)));
            string what = string.Join("; ", request.Transformations.Where(static entry => entry.Invalidates).Select(static entry => $"{entry.Type} at {entry.Path ?? "?"} ({entry.Reason ?? "no reason"})"));
            if (predicted)
            {
                evidence.Add($"request #{request.Index}: input_transformations {what}, after a journaled rebase of that request");
            }
            else
            {
                fails.Add($"request #{request.Index}: input_transformations {what}, which no journaled rebase predicted");
            }
        }

        return (fails, evidence);
    }

    /// <summary>The request whose compile journaled the event of key <paramref name="key"/>, when the alignment has it.</summary>
    public static Exchange? RequestOf(IReadOnlyList<(string Key, long Seq, Exchange? Request)> aligned, string key)
    {
        ArgumentNullException.ThrowIfNull(aligned);
        return aligned.FirstOrDefault(one => string.Equals(one.Key, key, StringComparison.Ordinal)).Request;
    }
}
