using System.Globalization;

namespace Ag1.LiveSmoke;

/// <summary>
/// Scenario c, and d's check across turns: within a run of requests of one conversation, each request from the second on must read
/// from the cache everything the request before it read or wrote there, and no response may report a thinking block dropped or
/// invalidated. The fields it reads, of each response: <c>usage.cache_read_input_tokens</c> and <c>usage.cache_creation_input_tokens</c>
/// (of <c>message_start</c>, merged with <c>message_delta</c>'s), <c>input_transformations</c> (on <c>message_start.message</c> or on
/// <c>message_delta</c>; present on every response while the beta <c>thinking-binding-controls-2026-08-01</c> is sent), and the
/// unpublished <c>anthropic-thinking-prefix-mismatch</c> header. Of each request body: how many thinking blocks it replayed, and
/// whether it was the request before it with turns appended (<see cref="PrefixCheck"/>), which is evidence and never on its own a
/// failure: the API's own fields are the verdict.
/// </summary>
internal static class ContinuityVerdict
{
    /// <summary>The fails, the unseen and the evidence of <paramref name="requests"/>, in the order they were sent.</summary>
    public static (List<string> Fails, List<string> Unseen, List<string> Evidence) Judge(IReadOnlyList<Exchange> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var fails = new List<string>();
        var unseen = new List<string>();
        var evidence = new List<string>();
        if (requests.Count < 2)
        {
            unseen.Add(Invariant($"{requests.Count} request(s): a continuation needs at least two"));
            return (fails, unseen, evidence);
        }

        int replayed = 0;
        for (int index = 0; index < requests.Count; index++)
        {
            Exchange now = requests[index];
            evidence.Add(Line(now));
            if (now.Usage is null || now.Status != 200)
            {
                unseen.Add(Invariant($"request #{now.Index} did not complete with usage (status {now.Status?.ToString(CultureInfo.InvariantCulture) ?? "none"}{(now.Refused is null ? string.Empty : ", refused: " + now.Refused)})"));
                continue;
            }

            Bindings(now, fails, unseen);
            if (index == 0)
            {
                continue;
            }

            replayed += now.ThinkingBlocksSent;
            Exchange before = requests[index - 1];
            if (before.Usage is not { } earlier)
            {
                continue;
            }

            long expected = earlier.CacheRead + earlier.CacheCreation;
            if (expected == 0)
            {
                unseen.Add(Invariant($"request #{before.Index} neither read nor wrote the cache, so #{now.Index} has no cached prefix to read"));
            }
            else if (now.Usage.CacheRead < expected)
            {
                fails.Add(Invariant($"request #{now.Index} read {now.Usage.CacheRead} tokens from the cache, less than the {expected} that #{before.Index} read ({earlier.CacheRead}) or wrote ({earlier.CacheCreation}); prefix {now.Prefix ?? "not compared"}"));
            }
        }

        if (replayed == 0)
        {
            unseen.Add("no request after the first replayed a thinking block, so whether thinking survives cannot be seen");
        }

        return (fails, unseen, evidence);
    }

    private static void Bindings(Exchange now, List<string> fails, List<string> unseen)
    {
        if (!now.TransformationsReported)
        {
            unseen.Add(Invariant($"request #{now.Index}: the response carried no input_transformations, so the thinking-block check did not report"));
        }

        foreach (Transformation entry in now.Transformations)
        {
            if (entry.Invalidates)
            {
                fails.Add(Invariant($"request #{now.Index}: input_transformations reports {entry.Type} at {entry.Path ?? "?"} ({entry.Reason ?? "no reason"})"));
            }
        }

        if (now.DiagnosisHeader is { } diagnosis)
        {
            fails.Add(Invariant($"request #{now.Index}: anthropic-thinking-prefix-mismatch: {diagnosis}"));
        }
    }

    private static string Line(Exchange one)
    {
        string usage = one.Usage is { } figures
            ? Invariant($"input {figures.Input}, cache_creation {figures.CacheCreation}, cache_read {figures.CacheRead}, output {figures.Output}")
            : "no usage";
        string transformations = !one.TransformationsReported ? "absent"
            : one.Transformations.Count == 0 ? "[]"
            : string.Join("; ", one.Transformations.Select(static entry => $"{entry.Type} {entry.Path} {entry.Reason}"));
        return Invariant($"#{one.Index} {one.RequestId ?? "-"}: {usage}; input_transformations {transformations}; thinking blocks sent {one.ThinkingBlocksSent}; prefix {one.Prefix ?? "first of its conversation"}; diagnosis header {one.DiagnosisHeader ?? "absent"}");
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
