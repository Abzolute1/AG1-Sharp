using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Ids;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Review;

/// <summary>
/// Where a reviewer's <c>verdict</c> calls are answered (2026-12-10). Every quote of a call is checked before the call is answered. A
/// call is final when everything in it verified and it either has a standing finding or lacks nothing a pass needs, or when it is the
/// third call; otherwise its answer lists each entry that did not verify with the exact reason, and what a pass still lacks, and asks for
/// the verdict again. What the final call holds that still does not verify is dropped, and kept with its text and its reason.
/// </summary>
internal sealed class VerdictDesk
{
    /// <summary>The most <c>verdict</c> calls one review makes; the last is final whatever it holds.</summary>
    public const int MostCalls = 3;

    private readonly ReviewGoal _goal;

    public VerdictDesk(ReviewGoal goal) => _goal = goal;

    /// <summary>The final verdict and the operation of its call; null until a call was final.</summary>
    public (ReviewVerdict Verdict, OperationId Operation)? Final { get; private set; }

    /// <summary>The latest verdict and the operation of its call, final or not; null until the first call.</summary>
    public (ReviewVerdict Verdict, OperationId Operation)? Latest { get; private set; }

    /// <summary>How many <c>verdict</c> calls were answered.</summary>
    public int Calls { get; private set; }

    /// <summary>Checks the verdict of the call <paramref name="operation"/> made with <paramref name="arguments"/>, and answers it.</summary>
    public async Task<KernelPlan> AnswerAsync(ExecutionScope scope, OperationRecord operation, JsonElement arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(operation);
        if (Final is not null)
        {
            return Answer("The verdict is already final; this call changed nothing. The review is over: end without another call.", final: true);
        }

        Calls++;
        (IReadOnlyList<VerdictEntry> findings, IReadOnlyList<VerdictEntry> checkedEntries) = VerdictEntry.Read(arguments);
        var check = new FindingCheck(_goal, await ReviewSeen.LoadAsync(scope.Record, scope.Ports.Blobs, cancellationToken).ConfigureAwait(false), new WorkspaceLines(scope, "verdict-" + Calls.ToString(CultureInfo.InvariantCulture)));
        var verified = new List<VerdictEntry>();
        var unverified = new List<(VerdictEntry Entry, string Reason)>();
        var named = new List<(string Name, string Reason)>();
        foreach ((string list, IReadOnlyList<VerdictEntry> entries) in new[] { ("findings", findings), ("checked", checkedEntries) })
        {
            for (int index = 0; index < entries.Count; index++)
            {
                if (await check.ProblemAsync(entries[index], cancellationToken).ConfigureAwait(false) is { } problem)
                {
                    unverified.Add((entries[index], problem));
                    named.Add((string.Create(CultureInfo.InvariantCulture, $"{list}[{index + 1}] (\"{Clip(entries[index].Requirement)}\")"), problem));
                }
                else
                {
                    verified.Add(entries[index]);
                }
            }
        }

        VerdictEntry[] standing = [.. verified.Where(static entry => entry.IsFinding)];
        IReadOnlyList<string> lacking = standing.Length == 0 ? ReviewVerdict.Shortfall(_goal, verified) : [];
        var verdict = new ReviewVerdict(standing, [.. verified.Where(static entry => !entry.IsFinding)], unverified, lacking, Calls);
        Latest = (verdict, operation.Id);
        bool final = Calls >= MostCalls || (unverified.Count == 0 && (standing.Length > 0 || lacking.Count == 0));
        if (final)
        {
            Final = Latest;
        }

        return Answer(Words(verdict, named, final), final);
    }

    private static string Words(ReviewVerdict verdict, List<(string Name, string Reason)> named, bool final)
    {
        var text = new StringBuilder();
        if (final)
        {
            text.Append(CultureInfo.InvariantCulture, $"Recorded as final: {verdict.Standing.Count} finding(s) stand, {verdict.Checked.Count} checked entr{(verdict.Checked.Count == 1 ? "y" : "ies")} verified, {verdict.Unverified.Count} entr{(verdict.Unverified.Count == 1 ? "y" : "ies")} dropped. ");
            text.Append(verdict.Passed ? "The review passes." : "The review fails: " + verdict.Reason + ".");
            Unverified(text, named, "Dropped, as they did not verify:");
            return text.Append("\nThe review is over: end without another call.").ToString();
        }

        text.Append(CultureInfo.InvariantCulture, $"Not final (verdict call {verdict.Call} of {MostCalls}; the last is final, and what does not verify then is dropped).");
        Unverified(text, named, "These entries did not verify. Correct each (copy the words exactly, and cite where they stand) or withdraw it:");
        if (verdict.Lacking.Count > 0)
        {
            text.Append("\nA verdict without a standing finding passes only when it has enough verified checked entries. It lacks: ").Append(string.Join("; ", verdict.Lacking)).Append('.');
        }

        return text.Append("\nThen call verdict again with the whole verdict, the entries that verified included.").ToString();
    }

    private static void Unverified(StringBuilder text, List<(string Name, string Reason)> named, string heading)
    {
        if (named.Count == 0)
        {
            return;
        }

        text.Append('\n').Append(heading);
        foreach ((string name, string reason) in named)
        {
            text.Append("\n- ").Append(name).Append(": ").Append(reason).Append('.');
        }
    }

    private static KernelPlan Answer(string message, bool final) => new([], CognitionJson.Build(writer =>
    {
        writer.WriteString("message", message);
        writer.WriteBoolean("final", final);
    }));

    private static string Clip(string text)
    {
        string line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= 60 ? line : line[..57] + "...";
    }
}
