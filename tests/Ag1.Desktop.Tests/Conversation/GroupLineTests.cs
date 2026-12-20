using Ag1.Contracts.Events;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Tools.Catalog;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The group's one line and its rows (D-P8-65; the owner, 2026-12-04): every tool of the catalog has its own words, never a generic
/// "used a tool"; what did not succeed is said with why, in one line ("11 to-dos were not added: wrong format"); a long run of one kind
/// shows its first rows and "8 more"; and a file written in one call too big for the Host to carry whole is still named. The items are
/// test data, as <c>conversation.read</c> gives them.
/// </summary>
public sealed class GroupLineTests
{
    private const string Id = "trn_a";

    public static TheoryData<string> CatalogTools() => [.. ToolCatalog.CreateDefault().Entries.Select(static entry => entry.Name)];

    [Fact]
    public void Reporting_a_goal_result_does_not_claim_the_user_accepted_it()
    {
        // A successful complete call can leave the goal waiting for a human decision.
        ToolCallItem report = new(Id, "c1", "complete", string.Empty, "{}", "done", null);

        Assert.Equal("Reporting the result", LivePhrases.Running(report));
        Assert.Equal("reported the result", GroupWords.Done([report]));
        Assert.Equal("Reporting the result…", ToolPhrases.Running("complete", string.Empty));
        Assert.Equal("Reported the result", ToolPhrases.Done("complete", string.Empty));
    }

    [Theory]
    [MemberData(nameof(CatalogTools))]
    public void Every_tool_of_the_catalog_has_its_own_words_in_the_group_line_and_on_the_live_line(string tool)
    {
        // An op the tools that have one share; the others take no notice of it.
        const string Arguments = """{"op":"list"}""";
        ToolCallItem done = new(Id, "c1", tool, string.Empty, Arguments, "done", null);
        string kind = ToolKinds.Of(tool, Arguments);
        string generic = "Using " + tool.Replace('_', ' ');

        Assert.NotEqual(ToolKinds.Other, kind, StringComparer.Ordinal);
        Assert.DoesNotContain("tool", GroupWords.Counted(kind, [done]).Replace("connected tool", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("step", GroupWords.Failed(kind, "failed", 1) + GroupWords.Failed(kind, "failed", 2), StringComparison.Ordinal);
        Assert.NotEqual(generic, LivePhrases.Running(done with { Outcome = "running" }), StringComparer.Ordinal);
        Assert.NotEqual(generic, LivePhrases.Drafting(tool, null, 10, 1).Head, StringComparer.Ordinal);
    }

    [Fact]
    public void A_refused_batch_of_to_dos_is_said_with_its_count_and_why_in_one_line()
    {
        string many = "[" + string.Join(",", Enumerable.Repeat("""{"text":"A step."}""", 11)) + "]";
        WorkBlock work = Only(Laid(Ended(Answer(1, Call("t1", "todo", string.Empty, $$"""{"op":"add","items":{{many}}}""", "refused")))));

        Assert.Equal("11 to-dos were not added: wrong format", work.Summary);
        WorkRow row = Assert.Single(work.Rows);
        Assert.Equal("Not run", row.State);
    }

    [Fact]
    public void What_failed_is_said_after_what_was_done_with_the_reason_its_code_stands_for()
    {
        WorkBlock work = Only(Laid(Ended(Answer(
            1,
            Call("c1", "read", "NOTES.md", """{"path":"NOTES.md"}""", "done"),
            Call("c2", "read", "gone.md", """{"path":"gone.md"}""", "failed", "AG1-PTH-005"),
            Call("c3", "edit", "NOTES.md", """{"path":"NOTES.md"}""", "failed", "AG1-TOL-008")))));

        Assert.Equal("Read NOTES.md, a file could not be read: no such file, a file was not changed: the text to replace was not found", work.Summary);
        Assert.DoesNotContain("AG1-", work.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_run_of_one_kind_shows_its_first_rows_and_how_many_more_until_the_reader_shows_them_all()
    {
        ToolCallItem[] reads = [.. Enumerable.Range(1, 11).Select(static n => Call("r" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), "read", $"notes/{n}.md", "{}", "done"))];
        WorkBlock work = Only(Laid(Ended(Answer(1, [.. reads, Call("s1", "shell", "dotnet test", """{"command":"dotnet test"}""", "done")]))));

        Assert.Equal("Read 11 files, ran a command", work.Summary);
        Assert.Equal((2, "8 more", work.AutomationId + ".more"), (work.FoldAfter, work.MoreRows, work.MoreRowsId));
        Assert.Equal([false, false, false, true, true, true, true, true, true, true, true, false], work.Rows.Select(static row => row.IsFolded));

        work.ShowAllRows();
        Assert.Equal((-1, string.Empty), (work.FoldAfter, work.MoreRows));
        Assert.All(work.Rows, static row => Assert.False(row.IsFolded));
    }

    [Fact]
    public void A_file_written_in_one_call_too_big_to_carry_whole_is_still_named()
    {
        // The Host cuts a call's arguments it sends; the summary it read from the whole call names the file.
        string arguments = ("{\"content\":\"" + new string('x', 200_000) + "\",\"path\":\"src/game/index.html\"}")[..4_096];
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Open(Answer(1, Call("w1", "write", "src/game/index.html", arguments, "running")))]);
        Assert.Equal("Writing index.html", Assert.Single(transcript.Blocks.OfType<StatusBlock>()).Text);

        WorkBlock work = Only(Laid(Ended(Answer(1, Call("w1", "write", "src/game/index.html", arguments, "done")))));
        Assert.Equal("Wrote index.html", work.Summary);
        Assert.Contains("index.html", Assert.Single(work.Rows).Text, StringComparison.Ordinal);
    }

    private static System.Collections.ObjectModel.ObservableCollection<TranscriptBlock> Laid(TurnItem turn)
    {
        var transcript = new TranscriptViewModel(new FakeTimeProvider());
        transcript.Apply([turn]);
        return transcript.Blocks;
    }

    private static WorkBlock Only(IEnumerable<TranscriptBlock> blocks) => Assert.Single(blocks.OfType<WorkBlock>());

    private static TurnItem Open(params AnswerItem[] answers) => new(Id, 10, "Q", false, answers, null, null);

    private static TurnItem Ended(params AnswerItem[] answers) => new(Id, 10, "Q", false, answers, TurnOutcome.EndTurn, 19, 1_000);

    private static AnswerItem Answer(int request, params ToolCallItem[] calls) =>
        new(Id, request, string.Empty, false, string.Empty, false, [.. calls.Select(static call => call.Tool)], 10, 100, calls);

    private static ToolCallItem Call(string id, string tool, string summary, string arguments, string outcome, string? detail = null) =>
        new(Id, id, tool, summary, arguments, outcome, detail);
}
