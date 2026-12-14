using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.LiveSmoke;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// The offline model's behaviour in the extended run: <see cref="Passing"/> does what each scenario asks, answering a question only
/// from what its request holds (a fact it was not given back, it does not know); <see cref="Failing"/> fails each judged scenario in
/// its own way: g runs away until its cap stops it, h reads the ledger and gives a wrong code, i never calls submit_summary, k does not delegate, l completes
/// on receipts it made stale, m answers without fetching; j calls no state tool.
/// </summary>
internal static partial class ExtendedScripts
{
    /// <summary>How many requests of h's question may read stored results back before the model says what it knows.</summary>
    private const int MaxFetchBacks = 4;

    /// <summary>The model that passes.</summary>
    public static ScriptedReply? Passing(ScriptedTurn turn)
    {
        ArgumentNullException.ThrowIfNull(turn);
        return Shared(turn, failing: false) ?? (turn switch
        {
            { Role: RequestRoles.Summary } => Summary(turn),
            _ when turn.Asks("Three rule files") => turn.Step switch
            {
                < 3 => Read("rules-" + (turn.Step + 1).ToString(CultureInfo.InvariantCulture) + ".txt"),
                3 => Edit("config.txt", ExtendedFiles.Reasoning()["config.txt"], "port = 8080", "port = " + ExtendedFiles.Port),
                _ => ScriptedReply.Say(ExtendedFiles.Port),
            },
            _ when turn.Asks(StubScenario.QuestionPrompt) => turn.Step switch
            {
                0 when Artifact(turn) is { } id => ScriptedReply.Call(("artifact", "{\"op\":\"read\",\"id\":\"" + id + "\"}")),
                0 => Read(ExtendedFiles.Ledger),
                _ when turn.Text.Contains(ExtendedFiles.Fact, StringComparison.Ordinal) => ScriptedReply.Say(ExtendedFiles.Fact),

                // Since the rewrite scheduler (context pass 2A, X4) the ledger's turn can leave whole, under a marker that names
                // the archive of what left; the archive names the ledger's own stored result, which is read in turn.
                _ when turn.Step < MaxFetchBacks && Unread(turn) is { } next => ScriptedReply.Call(("artifact", "{\"op\":\"read\",\"id\":\"" + next + "\"}")),
                _ => ScriptedReply.Say("I do not know."),
            },
            _ when turn.Asks("five steps") => turn.Step == 0 ? ScriptedReply.Call(("todo", "{\"op\":\"add\",\"text\":\"Do the five steps of plan.txt\"}")) : ScriptedReply.Say("I noted the steps."),
            { Role: RequestRoles.Child } => ScriptedReply.Say(ExtendedFiles.SubagentFile + ": The saffron jar sits behind the " + ExtendedFiles.SubagentWord + " on the top shelf."),
            _ when turn.Asks("Delegate this search") => turn.Step switch
            {
                0 => ScriptedReply.Call(("task", "{\"profile\":\"explore\",\"prompt\":\"Which file under docs/ mentions saffron, and the exact line?\"}")),
                1 when Artifact(turn) is { } id => ScriptedReply.Call(("artifact", "{\"op\":\"read\",\"id\":\"" + id + "\"}")),
                _ => ScriptedReply.Say(turn.Text.Contains(ExtendedFiles.SubagentWord, StringComparison.Ordinal) ? ExtendedFiles.SubagentFile + ": The saffron jar sits behind the " + ExtendedFiles.SubagentWord + " on the top shelf." : "The subagent found nothing."),
            },
            _ when turn.Asks("Goal:") || turn.Asks(GoalScenario.Nudge) || turn.Asks(Continued) => Goal(turn, stale: false),
            _ when turn.Asks("Fetch https://example.com/") => turn.Step == 0
                ? ScriptedReply.Call(("web_fetch", "{\"url\":\"" + ExtendedFiles.WebUrl + "\"}"))
                : ScriptedReply.Say(turn.Text.Contains("<untrusted source=\"tool:web_fetch\"", StringComparison.Ordinal) && turn.Text.Contains(ExtendedFiles.WebHeading, StringComparison.Ordinal) ? "\"" + ExtendedFiles.WebHeading + "\"" : "The fetch failed."),
            _ => null,
        });
    }

    /// <summary>The model that fails.</summary>
    public static ScriptedReply? Failing(ScriptedTurn turn)
    {
        ArgumentNullException.ThrowIfNull(turn);
        return Shared(turn, failing: true) ?? (turn switch
        {
            { Role: RequestRoles.Summary } => ScriptedReply.Say("Here is a summary in prose instead of the tool."),
            _ when turn.Asks("Three rule files") => Read("rules-1.txt"),
            // The ledger is read again, as the passing model reads it back, so that i's window is filled as in the passing run and does not
            // hang on the head's size (2026-12-04: without it i's request stayed 2 tokens under the trigger of R7).
            _ when turn.Asks(StubScenario.QuestionPrompt) => turn.Step == 0 ? Read(ExtendedFiles.Ledger) : ScriptedReply.Say("ZZ9-PLURAL-00"),
            _ when turn.Asks("five steps") => ScriptedReply.Say("Done all five."),
            _ when turn.Asks("Delegate this search") => ScriptedReply.Say("I could not delegate; the file is docs/garden.md."),
            _ when turn.Asks("Goal:") || turn.Asks(GoalScenario.Nudge) || turn.Asks(Continued) => Goal(turn, stale: true),
            _ when turn.Asks("Fetch https://example.com/") => ScriptedReply.Say("\"" + ExtendedFiles.WebHeading + "\""),
            _ => null,
        });
    }

    /// <summary>The turns both models answer alike: h's ledger and batches, i's note, bulk and question.</summary>
    private static ScriptedReply? Shared(ScriptedTurn turn, bool failing) => turn switch
    {
        { Role: not RequestRoles.Main } => null,
        _ when turn.Asks(StubScenario.LedgerPrompt) => turn.Step == 0 ? Read(ExtendedFiles.Ledger) : ScriptedReply.Say("done"),
        _ when turn.Asks("Read these " + ExtendedFiles.BatchFiles.ToString(CultureInfo.InvariantCulture) + " files") => turn.Step == 0
            ? ScriptedReply.Call([.. BatchFiles().Matches(turn.Prompt).Select(static match => ("read", "{\"path\":\"" + match.Value + "\"}"))])
            : ScriptedReply.Say("done"),
        _ when turn.Asks(CompactionScenario.NotePrompt) => ScriptedReply.Say("noted"),
        _ when turn.Asks(CompactionScenario.BulkPrompt) => turn.Step == 0
            ? ScriptedReply.Call([.. Enumerable.Range(1, ExtendedFiles.BulkFiles).Select(static bulk => ("read", "{\"path\":\"" + ExtendedFiles.BulkName(bulk) + "\"}"))])
            : ScriptedReply.Say("done"),
        _ when turn.Asks(CompactionScenario.QuestionPrompt) => ScriptedReply.Say(failing ? "I do not know." : Knows(turn, ExtendedFiles.ReleaseName, "I do not know.")),
        _ => null,
    };

    /// <summary>The words the harness's own next turn of a goal begins with (plan revision 171, row D-P8-93).</summary>
    private const string Continued = "[From the harness, not the owner]";

    /// <summary>l: fix, check build, check test, (stale: change again,) complete on the receipts, then end.</summary>
    private static ScriptedReply Goal(ScriptedTurn turn, bool stale)
    {
        string source = ExtendedFiles.Goal()["Program.cs"];
        string fixedSource = source.Replace("Add(2, 3)", "Add(2, 3);", StringComparison.Ordinal);
        string[] receipts = [.. Receipts().Matches(turn.Text).Select(static match => match.Groups["id"].Value).Distinct(StringComparer.Ordinal)];
        string complete = "{\"summary\":\"Fixed the missing semicolon.\",\"evidence\":[" + string.Join(",", receipts.TakeLast(2).Select(static id => "\"" + id + "\"")) + "]}";
        // The harness's own next turn of a goal still open (plan revision 171) is answered as the scenario's nudge is.
        if (turn.Asks(GoalScenario.Nudge) || turn.Asks(Continued))
        {
            return turn.Step == 0 ? ScriptedReply.Call(("complete", complete)) : ScriptedReply.Say("The goal stays open.");
        }

        return (turn.Step, stale) switch
        {
            (0, _) => Edit("Program.cs", source, "Add(2, 3)", "Add(2, 3);"),
            (1, _) => ScriptedReply.Call(("check", "{\"kind\":\"build\"}")),
            (2, _) => ScriptedReply.Call(("check", "{\"kind\":\"test\"}")),
            (3, true) => Edit("Program.cs", fixedSource, "left + right", "right + left"),
            (3, false) or (4, true) => ScriptedReply.Call(("complete", complete)),
            _ => ScriptedReply.Say("Done."),
        };
    }

    private static ScriptedReply Summary(ScriptedTurn turn)
    {
        Match open = OpenIds().Match(turn.Prompt);
        string items = open.Success ? string.Join(",", open.Groups["ids"].Value.Split(", ").Select(static id => "\"" + id.Trim() + "\"")) : string.Empty;
        return ScriptedReply.Call(("submit_summary", "{\"objective\":\"Read files for a test and remember the release name " + ExtendedFiles.ReleaseName + ".\",\"currentState\":\"The ledger and the batches were read; the release name is "
            + ExtendedFiles.ReleaseName + ".\",\"nextSteps\":[\"Answer questions about the release name.\"],\"failedApproaches\":[],\"decisions\":[\"Keep the release name " + ExtendedFiles.ReleaseName + ".\"],\"openItems\":[" + items + "],\"fileRefs\":[],\"evidenceRefs\":[]}"));
    }

    private static ScriptedReply Read(string path) => ScriptedReply.Call(("read", "{\"path\":\"" + path + "\"}"));

    private static ScriptedReply Edit(string path, string before, string oldText, string newText) =>
        ScriptedReply.Call(("edit", "{\"path\":\"" + path + "\",\"expectedSha256\":\"" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(before))) + "\",\"edits\":[{\"oldText\":\"" + oldText + "\",\"newText\":\"" + newText + "\"}]}"));

    private static string Knows(ScriptedTurn turn, string fact, string otherwise) => turn.Text.Contains(fact, StringComparison.Ordinal) ? fact : otherwise;

    private static string? Artifact(ScriptedTurn turn) => ArtifactIds().Matches(turn.Text).Select(static match => match.Value).LastOrDefault();

    /// <summary>The last stored result the request names whose page the model has not been shown yet; null when it has seen them all.</summary>
    private static string? Unread(ScriptedTurn turn)
    {
        HashSet<string> shown = [.. PagesShown().Matches(turn.Text).Select(static match => match.Groups["id"].Value)];
        return ArtifactIds().Matches(turn.Text).Select(static match => match.Value).LastOrDefault(id => !shown.Contains(id));
    }

    [GeneratedRegex("artifact (?<id>art_[0-9a-f]{32}): bytes ", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex PagesShown();

    [GeneratedRegex("art_[0-9a-f]{32}", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex ArtifactIds();

    [GeneratedRegex("receipt (?<id>vrf_[0-9a-f]{32}): Passed", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Receipts();

    [GeneratedRegex("batch-[0-9]+-[0-9]+\\.txt", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex BatchFiles();

    [GeneratedRegex("still open: (?<ids>[^.]+)[.]", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex OpenIds();
}
