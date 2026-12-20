using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The work list of Session-v11 (the owner's step list of 2026-12-03): each call one plain sentence, the model's own description
/// when it gave one, a command said plainly otherwise; one quiet line per group with the time worked; a running row's live state and
/// time; each row's detail in place (a diff, a command, a pattern); and the line under a turn that is being retried. The items are
/// test data, built by hand as <c>conversation.read</c> would give them.
/// </summary>
public sealed class WorkListTests
{
    private const string Edit = """{"path":"NOTES.md","edits":[{"oldText":"a\nb\n","newText":"b\na\n"}]}""";

    [Theory]
    [InlineData("read", "NOTES.md", """{"path":"NOTES.md"}""", false, "Read NOTES.md")]
    [InlineData("read", "NOTES.md", """{"path":"NOTES.md"}""", true, "Reading NOTES.md")]
    [InlineData("edit", "NOTES.md", Edit, false, "Edited NOTES.md")]
    [InlineData("shell", "git status --short", """{"command":"git status --short","description":"Checked the working tree for other changes"}""", false, "Checked the working tree for other changes")]
    [InlineData("shell", "dotnet test", """{"command":"dotnet test"}""", false, "Ran the tests")]
    [InlineData("shell", "dotnet test", """{"command":"dotnet test"}""", true, "Running the tests")]
    [InlineData("shell", "npm run lint", """{"command":"npm run lint"}""", false, "Ran npm run lint")]
    [InlineData("grep", "^## \\d{4}", """{"pattern":"^## \\d{4}","path":"notes"}""", false, "Searched for “^## \\d{4}” in notes")]
    [InlineData("grep", "Undated", """{"pattern":"Undated","description":"found the dated headings in both files."}""", false, "Found the dated headings in both files")]
    [InlineData("ls", "", "{}", false, "Listed the folder")]
    [InlineData("task", "Find the dated notes", """{"profile":"explore","prompt":"Find the dated notes.\nThen stop."}""", false, "Explore · Find the dated notes")]
    [InlineData("web_search", "rust ownership", """{"query":"rust ownership"}""", false, "Searched the web for “rust ownership”")]
    public void Each_call_is_one_plain_sentence(string tool, string summary, string arguments, bool running, string said) =>
        Assert.Equal(said, WorkWords.Sentence(tool, summary, arguments, running));

    [Theory]
    [InlineData("dotnet test -c Release", "Running the tests")]
    [InlineData("dotnet test; echo next", "Running a command")]
    [InlineData("git status\nother", "Running a command")]
    [InlineData("tool --private-argument value", "Running a command")]
    public void A_running_command_uses_the_same_short_action_as_the_folded_step(string command, string expected)
    {
        var call = new ToolCallItem("turn", "call", "shell", command, "{}", "running", null);
        Assert.Equal(expected, LivePhrases.Running(call));
    }

    [Fact]
    public void A_single_completed_command_explains_its_purpose_without_promoting_the_command_line()
    {
        WorkBlock Show(string line, string arguments, string outcome = "done") =>
            Only(Laid(Turn(true, 42, Step(1, ("c1", "shell", line, arguments, outcome)))));

        WorkBlock tests = Show("dotnet test", "{}");
        Assert.Equal(WorkSymbol.Terminal, tests.Symbol);
        Assert.Equal("Ran the tests", tests.Summary);
        const string description = """{"command":"build.ps1","description":"rebuilt the desktop app."}""";
        Assert.Equal("Rebuilt the desktop app", Show("build.ps1", description).Summary);
        Assert.Equal("Ran a command", Show("dotnet test && echo other", "{}").Summary);
        Assert.Equal("Ran a command", Show("tool --input private", "{}").Summary);
        Assert.DoesNotContain("Rebuilt", Show("build.ps1", description, "failed").Summary, StringComparison.Ordinal);
        Assert.Equal(WorkSymbol.Document, Only(Laid(Turn(true, 42, Step(1, ("c2", "read", "notes", "{}", "done"))))).Symbol);
    }

    [Fact]
    public void An_ended_turns_line_says_how_long_it_worked_and_what_it_did_in_the_order_it_did_it()
    {
        WorkBlock work = Only(Laid(Turn(
            ended: true,
            elapsed: 38_200,
            Step(1, ("c1", "read", "NOTES.md", """{"path":"NOTES.md"}""", "done"), ("c2", "read", "notes/2026-11.md", """{"path":"notes/2026-11.md"}""", "done")),
            Step(2, ("c3", "shell", "git status", """{"command":"git status"}""", "done"), ("c4", "shell", "dotnet test", """{"command":"dotnet test"}""", "done")),
            Step(3, ("c5", "edit", "NOTES.md", Edit, "done")))));

        Assert.Equal("Worked for 38s · read 2 files, ran 2 commands, edited NOTES.md", work.Summary);
        Assert.False(work.IsExpanded);
        Assert.Equal(["Read NOTES.md", "Read notes/2026-11.md", "Checked the working tree", "Ran the tests", "Edited NOTES.md"], work.Rows.Select(static row => row.Text), StringComparer.Ordinal);
        Assert.All(work.Rows, static row => Assert.Equal((false, string.Empty), (row.IsRunning, row.State)));
    }

    [Fact]
    public void A_group_of_a_running_turn_stays_folded_says_what_is_done_and_its_running_row_counts_its_time_until_it_ends()
    {
        var time = new Ag1.Desktop.Tests.Support.SettableTime(new DateTimeOffset(2026, 12, 3, 22, 0, 0, TimeSpan.Zero));
        var transcript = new TranscriptViewModel(time);
        AnswerItem reading = Step(1, ("c1", "read", "NOTES.md", "{}", "done"), ("c2", "shell", "dotnet test", """{"command":"dotnet test"}""", "running"));
        transcript.Apply([Turn(ended: false, elapsed: null, reading)]);
        WorkBlock work = Only(transcript.Blocks);
        WorkRow tests = work.Rows[1];

        // What runs is said once, by the live line under the turn; the group says only what is done, without a time, and stays folded.
        Assert.Equal(("Read NOTES.md", false, true, "Running the tests"), (work.Summary, work.IsExpanded, work.IsRunning, tests.Text));
        Assert.Equal("Running the tests", Assert.Single(transcript.Blocks.OfType<StatusBlock>()).Text);

        // Read again twelve seconds later, still running: the row is the same one and counts from when it was first seen.
        time.Advance(TimeSpan.FromSeconds(12));
        transcript.Apply([Turn(ended: false, elapsed: null, reading with { Request = 1 }) with { Answers = [reading, Step(2)] }]);
        Assert.Same(tests, Only(transcript.Blocks).Rows[1]);
        Assert.Equal("0:12", tests.Elapsed(time.GetUtcNow()));
        Assert.False(work.IsExpanded);

        AnswerItem ended = Step(1, ("c1", "read", "NOTES.md", "{}", "done"), ("c2", "shell", "dotnet test", """{"command":"dotnet test"}""", "failed"));
        transcript.Apply([Turn(ended: true, elapsed: 14_000, ended)]);
        Assert.Equal((false, null, "Failed", string.Empty), (tests.IsRunning, tests.Since, tests.State, tests.Elapsed(time.GetUtcNow())));
        Assert.Equal("Worked for 14s · read NOTES.md, a command failed", Only(transcript.Blocks).Summary);
        Assert.False(Only(transcript.Blocks).IsExpanded);
        Assert.DoesNotContain(transcript.Blocks, static block => block is StatusBlock);
    }

    [Fact]
    public void A_group_that_ended_says_how_long_it_worked_while_the_turn_goes_on_and_a_group_with_nothing_done_draws_no_row()
    {
        var time = new Ag1.Desktop.Tests.Support.SettableTime(new DateTimeOffset(2026, 12, 3, 22, 0, 0, TimeSpan.Zero));
        var transcript = new TranscriptViewModel(time);
        AnswerItem reading = Step(1, ("c1", "read", "NOTES.md", "{}", "running"));
        transcript.Apply([Turn(ended: false, elapsed: null, reading)]);
        Assert.Empty(transcript.Blocks.OfType<WorkBlock>());

        // Nine seconds later the read has ended, the model said something, and a command runs: the first group says its time; the
        // second has nothing done to say yet, so it draws no row, and the live line says what runs.
        time.Advance(TimeSpan.FromSeconds(9));
        AnswerItem read = Step(1, ("c1", "read", "NOTES.md", "{}", "done"));
        AnswerItem testing = Step(2, ("c2", "shell", "dotnet test", """{"command":"dotnet test"}""", "running")) with { Text = "Now the tests." };
        transcript.Apply([Turn(ended: false, elapsed: null, read, testing)]);

        WorkBlock group = Only(transcript.Blocks);
        Assert.Equal(("Worked for 9s · read NOTES.md", false), (group.Summary, group.IsRunning));
        Assert.Equal("Running the tests", Assert.Single(transcript.Blocks.OfType<StatusBlock>()).Text);
    }

    [Fact]
    public void A_group_read_from_the_record_says_the_models_time_and_its_share_of_the_tools_time()
    {
        AnswerItem first = Step(1, ("c1", "read", "a.txt", "{}", "done")) with { ElapsedMs = 4_000 };
        AnswerItem second = Step(2, ("c2", "read", "b.txt", "{}", "done")) with { Text = "Now b.", ElapsedMs = 6_000 };
        AnswerItem said = Step(3) with { Text = "Done.", ElapsedMs = 2_000 };

        // 30 s in all, 12 s of it the model's: 18 s of tools, shared by the two groups' one call each.
        WorkBlock[] groups = [.. Laid(Turn(ended: true, elapsed: 30_000, first, second, said)).OfType<WorkBlock>()];

        Assert.Equal(["Worked for 13s · read a.txt", "Worked for 15s · read b.txt"], groups.Select(static group => group.Summary), StringComparer.Ordinal);
    }

    [Fact]
    public void A_row_opens_in_place_to_its_diff_its_command_or_its_pattern()
    {
        WorkBlock work = Only(Laid(Turn(
            ended: true,
            elapsed: 1_000,
            Step(1, ("c1", "edit", "NOTES.md", Edit, "done"), ("c2", "shell", "dotnet test", """{"command":"dotnet test --filter Notes","cwd":"tests"}""", "done"), ("c3", "grep", "Undated", """{"pattern":"Undated"}""", "done")))));
        WorkRow edit = work.Rows[0];
        WorkRow command = work.Rows[1];

        Assert.False(edit.IsExpanded);
        edit.Toggle();
        Assert.True(edit.IsExpanded);
        Assert.Equal(WorkDetailKind.Diff, edit.DetailKind);
        // A line both sides keep is shown unchanged between the changes (the polish pass of 2026-12-03), not removed and added again.
        Assert.Equal([(DiffLineKind.Removed, "a"), (DiffLineKind.Unchanged, "b"), (DiffLineKind.Added, "a")], edit.Lines.Select(static line => (line.Kind, line.Text)));
        Assert.Equal((WorkDetailKind.Code, "dotnet test --filter Notes", "In tests"), (command.DetailKind, command.Code, command.Note));
        Assert.Equal((WorkDetailKind.Code, "Undated"), (work.Rows[2].DetailKind, work.Rows[2].Code));
    }

    [Fact]
    public void Review_opens_the_written_file_with_the_exact_added_line()
    {
        var transcript = new TranscriptViewModel(TimeProvider.System);
        transcript.Apply([Turn(ended: true, elapsed: 1_000, Step(1,
            ("c1", "write", "docs/notes.md", """{"path":"docs/notes.md","content":"# Notes\n\n- one\n- two\n"}""", "done"),
            ("c2", "write", "src/tidy.ps1", """{"path":"src/tidy.ps1","content":"Get-ChildItem\n"}""", "done")))]);
        var change = transcript.Reveal(@"docs\notes.md");
        Assert.NotNull(change);
        WorkBlock group = Assert.IsType<WorkBlock>(transcript.Blocks[change.Value.Index]);
        Assert.True(group.IsExpanded);
        WorkRow opened = Assert.Single(group.Rows, static row => row.IsExpanded);
        Assert.Same(opened, change.Value.Row);
        Assert.Equal("docs/notes.md", opened.ChangedPath);
        Assert.Equal(new DiffLine(DiffLineKind.Added, "# Notes"), opened.Lines[0]);
    }

    [Fact]
    public void Review_unfolds_the_selected_change_even_in_the_middle_of_a_long_run()
    {
        var transcript = new TranscriptViewModel(TimeProvider.System);
        transcript.Apply([Turn(ended: true, elapsed: 1_000, Step(1,
            ("a", "edit", "a.md", """{"path":"a.md"}""", "done"),
            ("b", "edit", "b.md", """{"path":"b.md"}""", "done"),
            ("c", "edit", "c.md", """{"path":"c.md"}""", "done"),
            ("d", "edit", "NOTES.md", Edit, "done"),
            ("e", "edit", "e.md", """{"path":"e.md"}""", "done"),
            ("f", "edit", "f.md", """{"path":"f.md"}""", "done")))]);
        WorkBlock group = Only(transcript.Blocks);
        Assert.True(group.Rows[3].IsFolded);
        var change = transcript.Reveal("NOTES.md");
        Assert.NotNull(change);
        Assert.Same(group, transcript.Blocks[change.Value.Index]);
        Assert.Same(group.Rows[3], change.Value.Row);
        Assert.True(group.IsExpanded);
        Assert.True(group.Rows[3].IsExpanded);
        Assert.False(group.Rows[3].IsFolded);
        Assert.NotEmpty(group.Rows[3].Lines);
    }

    [Fact]
    public void Review_finds_the_last_successful_edit_by_path_even_if_the_label_was_shortened()
    {
        var transcript = new TranscriptViewModel(TimeProvider.System);
        transcript.Apply([Turn(ended: true, elapsed: 1_000, Step(1,
            ("first", "edit", "NOTES.md", Edit, "done"),
            ("latest", "edit", "NOTES…", Edit, "done"),
            ("failed", "edit", "NOTES.md", Edit, "failed")))]);
        Assert.Null(transcript.Reveal(string.Empty));
        Assert.Null(transcript.Reveal("other.md"));
        Assert.Null(transcript.Reveal("NOTES…"));
        var change = transcript.Reveal("NOTES.md");
        Assert.NotNull(change);
        WorkBlock group = Assert.IsType<WorkBlock>(transcript.Blocks[change.Value.Index]);
        Assert.Same(group.Rows[1], change.Value.Row);
        Assert.Same(group.Rows[1], Assert.Single(group.Rows, static row => row.IsExpanded));
        Assert.False(group.Rows[2].IsExpanded);
    }

    [Fact]
    public void A_long_diff_shows_its_first_lines_until_the_reader_asks_for_the_rest()
    {
        string lines = string.Join("\\n", Enumerable.Range(1, 30).Select(static line => line.ToString(CultureInfo.InvariantCulture)));
        string edit = "{\"path\":\"a.txt\",\"edits\":[{\"oldText\":\"x\",\"newText\":\"" + lines + "\"}]}";
        WorkRow row = Only(Laid(Turn(ended: true, elapsed: 1_000, Step(1, ("c1", "edit", "a.txt", edit, "done"))))).Rows[0];

        Assert.Equal((WorkRow.FirstLines, "Show 19 more lines"), (row.Lines.Count, row.More));
        row.ToggleLines();
        Assert.Equal((31, "Show fewer lines"), (row.Lines.Count, row.More));
    }

    [Fact]
    public void A_call_that_did_not_finish_says_so_in_a_word_and_its_reason_when_opened()
    {
        WorkRow row = Only(Laid(Turn(ended: true, elapsed: 1_000, Step(1, ("c1", "shell", "rm -rf /", """{"command":"rm -rf /"}""", "denied"))))).Rows[0];

        Assert.Equal(("Ran rm -rf /", "Not allowed", "Ran rm -rf /. Not allowed"), (row.Text, row.State, row.AutomationName));
        Assert.StartsWith("Not allowed", row.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void A_retried_request_drops_its_cut_answer_and_the_turn_says_retrying_until_text_streams_again()
    {
        var time = new Ag1.Desktop.Tests.Support.SettableTime(new DateTimeOffset(2026, 12, 3, 22, 0, 0, TimeSpan.Zero));
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Turn(ended: false, elapsed: null)]);
        transcript.Text("trn_a", "Half an ans");

        time.Advance(TimeSpan.FromSeconds(1));
        transcript.Withdraw("trn_a");
        Assert.DoesNotContain(transcript.Blocks, static block => block is AnswerBlock);
        Assert.Equal("Retrying", Assert.Single(transcript.Blocks.OfType<StatusBlock>()).Head);

        time.Advance(TimeSpan.FromSeconds(1));
        transcript.Text("trn_a", "A whole answer.");
        Assert.Equal("A whole answer.", Assert.Single(transcript.Blocks.OfType<AnswerBlock>()).Document.ToString());
        Assert.Equal("Writing", Assert.Single(transcript.Blocks.OfType<StatusBlock>()).Head);
    }

    [Fact]
    public void An_Ultra_turns_live_line_says_where_the_turn_stands()
    {
        var time = new Ag1.Desktop.Tests.Support.SettableTime(new DateTimeOffset(2026, 12, 3, 22, 0, 0, TimeSpan.Zero));
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Turn(ended: false, elapsed: null, Step(1, ("c1", "task", "Find the parser", """{"profile":"explore","prompt":"Find the parser"}""", "running")))]);
        Assert.Equal("Running an agent", Assert.Single(transcript.Blocks.OfType<StatusBlock>()).Head);

        time.Advance(TimeSpan.FromSeconds(1));
        transcript.Ultra("trn_a", "Scouting the code with 3 agents");

        Assert.Equal("Scouting the code with 3 agents", Assert.Single(transcript.Blocks.OfType<StatusBlock>()).Head);
    }

    [Theory]
    [InlineData(400, "1s")]
    [InlineData(38_200, "38s")]
    [InlineData(63_400, "1 min")]
    [InlineData(3_723_000, "1 h 2 min")]
    public void The_time_worked_is_said_short(long milliseconds, string said) => Assert.Equal(said, WorkWords.Short(milliseconds));

    [Theory]
    [InlineData(12, "0:12")]
    [InlineData(245, "4:05")]
    [InlineData(3_729, "1:02:09")]
    public void A_running_time_reads_as_a_clock(int seconds, string said) => Assert.Equal(said, WorkWords.Clock(TimeSpan.FromSeconds(seconds)));

    private static System.Collections.ObjectModel.ObservableCollection<TranscriptBlock> Laid(TurnItem turn)
    {
        var transcript = new TranscriptViewModel(TimeProvider.System);
        transcript.Apply([turn]);
        return transcript.Blocks;
    }

    private static WorkBlock Only(IEnumerable<TranscriptBlock> blocks) => Assert.Single(blocks.OfType<WorkBlock>());

    private static TurnItem Turn(bool ended, long? elapsed, params AnswerItem[] answers) =>
        new("trn_a", 1, "Q", false, answers, ended ? TurnOutcome.EndTurn : null, ended ? 9 : null, elapsed);

    private static AnswerItem Step(int request, params (string Id, string Tool, string Summary, string Arguments, string Outcome)[] calls) =>
        new("trn_a", request, string.Empty, false, string.Empty, false, [.. calls.Select(static call => call.Tool)], 1, 1, [.. calls.Select(static call => new ToolCallItem("trn_a", call.Id, call.Tool, call.Summary, call.Arguments, call.Outcome, string.Equals(call.Outcome, "denied", StringComparison.Ordinal) ? "the owner said no" : null))]);
}
