using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The one live line of an open turn (D-P8-65; coordinator's acceptance of 2026-12-04): while the model writes a long call the line names
/// the tool and its target and its size changes; after fifteen seconds without output it says it waits and for how long, and goes back
/// when output resumes; every line it shows comes from one kind of event the Host sends; its time counts from the turn's start and never
/// restarts; and a new meaning stays long enough on screen to be read. The events are test data, as the Host sends them.
/// </summary>
public sealed class LiveLineTests
{
    private const string Id = "trn_a";

    [Fact]
    public void While_a_long_call_is_written_the_line_names_the_tool_and_target_and_its_size_changes()
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Open()]);
        StatusBlock line = Line(transcript);
        Assert.Equal((LiveSource.Working, "Working"), (line.Source, line.Text));

        transcript.Activity(Id, TurnActivityStates.Waiting, string.Empty, 0, 0, null);
        Assert.Equal((LiveSource.Waiting, "Waiting for the model"), (line.Source, line.Text));

        // The path is not whole yet: the line says a file is written; under a kilobyte, no size.
        time.Advance(StatusBlock.MinShown);
        transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 400, null);
        Assert.Equal((LiveSource.Drafting, "Writing a file"), (line.Source, line.Text));

        // The path is read: the new words wait until the last were shown long enough, then come with the size.
        transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 2_048, "src/game/main.js");
        Assert.Equal("Writing a file", line.Text);
        Assert.NotNull(line.DueAt);
        time.Advance(StatusBlock.MinShown);
        line.Tick(time.GetUtcNow());
        Assert.Equal("Writing main.js · 2 KB", line.Text);

        // The size changes at once, the words staying: the screen reader is not told each count.
        transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 49_152, null);
        Assert.Equal(("Writing main.js · 48 KB", "Writing main.js"), (line.Text, line.AutomationName));
        transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 1_310_720, null);
        Assert.Equal("Writing main.js · 1.3 MB", line.Text);
    }

    [Fact]
    public void While_the_server_on_this_pc_reads_the_prompt_or_is_away_the_line_says_so_and_never_that_the_model_is_silent()
    {
        // The second live campaign of 2026-12-04 (D-P8-74): the owner once sat through nine silent minutes while a long prompt was read.
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Open()]);
        StatusBlock line = Line(transcript);

        transcript.Activity(Id, TurnActivityStates.Reading, string.Empty, 0, 0, null, 2_048, 28_924);
        Assert.Equal((LiveSource.Reading, "Reading the conversation · 2,048 of 28,924 tokens", "Reading the conversation"), (line.Source, line.Text, line.AutomationName));
        transcript.Activity(Id, TurnActivityStates.Reading, string.Empty, 0, 0, null, 4_096, 28_924);
        Assert.Equal("Reading the conversation · 4,096 of 28,924 tokens", line.Text);

        // A batch that takes longer than the quiet time is still reading, not a silent model.
        time.Advance(StatusBlock.Quiet + TimeSpan.FromSeconds(5));
        line.Tick(time.GetUtcNow());
        Assert.Equal(LiveSource.Reading, line.Source);

        transcript.Activity(Id, TurnActivityStates.ServerAway, string.Empty, 0, 0, null);
        Assert.Equal((LiveSource.ServerAway, "The model server on this PC is not answering yet · waiting for it to start"), (line.Source, line.Text));
        time.Advance(TimeSpan.FromMinutes(2));
        line.Tick(time.GetUtcNow());
        Assert.Equal(LiveSource.ServerAway, line.Source);

        // A reading state without a prompt size says nothing new.
        transcript.Activity(Id, TurnActivityStates.Reading, string.Empty, 0, 0, null, 5, 0);
        Assert.Equal(LiveSource.ServerAway, line.Source);
    }

    [Theory]
    [InlineData(TurnActivityStates.CreatingImage, "Creating image")]
    [InlineData(TurnActivityStates.EditingImage, "Editing image")]
    public void A_long_image_request_keeps_its_label_without_claiming_the_model_is_stalled(string activity, string label)
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Open()]);
        StatusBlock line = Line(transcript);
        transcript.Activity(Id, activity, string.Empty, 0, 0, null);
        Assert.Equal(label, line.AutomationName);
        time.Advance(TimeSpan.FromMinutes(6));
        line.Tick(time.GetUtcNow());
        Assert.Equal(label, line.Text);
        transcript.Activity(Id, TurnActivityStates.Waiting, string.Empty, 0, 0, null);
        Assert.Equal(LiveSource.Waiting, line.Source);
    }

    [Fact]
    public void After_fifteen_seconds_without_output_the_line_says_it_waits_and_for_how_long_and_goes_back_when_output_resumes()
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Open()]);
        StatusBlock line = Line(transcript);
        transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 49_152, "src/game/main.js");
        Assert.Equal("Writing main.js · 48 KB", line.Text);

        time.Advance(StatusBlock.Quiet - TimeSpan.FromSeconds(1));
        line.Tick(time.GetUtcNow());
        Assert.Equal("Writing main.js · 48 KB", line.Text);

        time.Advance(TimeSpan.FromSeconds(1));
        line.Tick(time.GetUtcNow());
        Assert.Equal((LiveSource.Stalled, "Waiting for the model · no output for 15s"), (line.Source, line.Text));
        time.Advance(TimeSpan.FromSeconds(25));
        line.Tick(time.GetUtcNow());
        Assert.Equal("Waiting for the model · no output for 40s", line.Text);

        // Output resumes: the specific words come back at once, the waiting words having been on screen long enough.
        transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 61_440, null);
        Assert.Equal((LiveSource.Drafting, "Writing main.js · 60 KB"), (line.Source, line.Text));

        // A bare "Working" stalls as well: it is never the line for long.
        transcript.Withdraw(Id);
        transcript.Tool(Id, new LiveToolItem("read", "done", "a.txt"));
        time.Advance(StatusBlock.Quiet);
        line.Tick(time.GetUtcNow());
        Assert.Equal(LiveSource.Stalled, Line(transcript).Source);
    }

    [Fact]
    public void Every_line_comes_from_one_kind_of_event_the_Host_sends()
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        var seen = new List<(LiveSource Source, string Text)>();
        void Then(Action happens)
        {
            time.Advance(StatusBlock.MinShown);
            happens();
            StatusBlock line = Line(transcript);
            line.Tick(time.GetUtcNow());
            seen.Add((line.Source, line.Text));
        }

        Then(() => transcript.Apply([Open()]));
        Then(() => transcript.Activity(Id, TurnActivityStates.Waiting, string.Empty, 0, 0, null));
        Then(() => transcript.Thinking(Id, "Look first."));
        Then(() => transcript.Text(Id, "Here is the plan."));
        Then(() => transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 2_048, "index.html"));
        Then(() => transcript.Rate(Id, string.Empty, generated: 200));
        Then(() => transcript.Tool(Id, new LiveToolItem("shell", "started", "dotnet test")));
        Then(() => transcript.Ask("apr_1", open: true));
        Then(() => transcript.Ask("apr_1", open: false));
        Then(() => transcript.Withdraw(Id));

        // The retry's request was sent: still the retry, until its answer brings output or none comes for long.
        Then(() => transcript.Activity(Id, TurnActivityStates.Waiting, string.Empty, 0, 0, null));
        Then(() => time.Advance(StatusBlock.Quiet));
        Then(() => transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 2_048, "b.html"));

        // A state of a later Host says nothing new.
        Then(() => transcript.Activity(Id, "compacting", string.Empty, 0, 0, null));

        // The server on this PC reads a long prompt, or is away (D-P8-74).
        Then(() => transcript.Activity(Id, TurnActivityStates.Reading, string.Empty, 0, 0, null, 2_048, 8_192));
        Then(() => transcript.Activity(Id, TurnActivityStates.ServerAway, string.Empty, 0, 0, null));
        Then(() => transcript.Activity(Id, TurnActivityStates.CreatingImage, string.Empty, 0, 0, null));
        Then(() => transcript.Activity(Id, TurnActivityStates.EditingImage, string.Empty, 0, 0, null));

        Assert.Equal(
            [
                (LiveSource.Working, "Working"),
                (LiveSource.Waiting, "Waiting for the model"),
                (LiveSource.Thinking, "Thinking"),
                (LiveSource.Answer, "Writing"),
                (LiveSource.Drafting, "Writing index.html · 2 KB"),
                (LiveSource.Generating, "Generating · 200 tokens"),
                (LiveSource.Running, "Running the tests"),
                (LiveSource.Asking, "Waiting for your answer"),
                (LiveSource.Running, "Running the tests"),
                (LiveSource.Retrying, "Retrying"),
                (LiveSource.Retrying, "Retrying"),
                (LiveSource.Stalled, "Waiting for the model · no output for 15s"),
                (LiveSource.Drafting, "Writing b.html · 2 KB"),
                (LiveSource.Drafting, "Writing b.html · 2 KB"),
                (LiveSource.Reading, "Reading the conversation · 2,048 of 8,192 tokens"),
                (LiveSource.ServerAway, "The model server on this PC is not answering yet · waiting for it to start"),
                (LiveSource.CreatingImage, "Creating image"),
                (LiveSource.EditingImage, "Editing image"),
            ],
            seen);
        Assert.Equal(Enum.GetValues<LiveSource>().Order(), seen.Select(static said => said.Source).Distinct().Order());
    }

    [Fact]
    public void The_time_on_the_line_counts_from_the_turns_start_and_never_restarts()
    {
        var time = new FakeTimeProvider();
        DateTimeOffset opened = time.GetUtcNow();
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Open()]);
        StatusBlock line = Line(transcript);
        Assert.Equal(opened, line.Since);

        // The words change many times; the time does not start again.
        foreach (string target in (string[])["a.txt", "b.txt", "c.txt"])
        {
            time.Advance(TimeSpan.FromSeconds(2));
            transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 100, target);
            transcript.Tool(Id, new LiveToolItem("write", "started", target));
            transcript.Tool(Id, new LiveToolItem("write", "done", string.Empty));
            transcript.Activity(Id, TurnActivityStates.Waiting, string.Empty, 0, 0, null);
        }

        transcript.Withdraw(Id);
        Assert.Same(line, Line(transcript));
        Assert.Equal(opened, line.Since);

        // The Host's record names when the turn started: an earlier start is taken, a later one never.
        transcript.Apply([Open() with { StartedUtc = opened - TimeSpan.FromSeconds(3) }]);
        Assert.Equal(opened - TimeSpan.FromSeconds(3), Line(transcript).Since);
        transcript.Apply([Open() with { StartedUtc = opened + TimeSpan.FromSeconds(5) }]);
        Assert.Equal(opened - TimeSpan.FromSeconds(3), Line(transcript).Since);
    }

    [Fact]
    public void Quick_calls_of_one_kind_are_counted_on_one_line()
    {
        var transcript = new TranscriptViewModel(new FakeTimeProvider());
        ToolCallItem[] todos = [.. Enumerable.Range(1, 11).Select(static n => Call("t" + n.ToString(System.Globalization.CultureInfo.InvariantCulture), "todo", """{"op":"add","text":"A step."}""", n < 7 ? "done" : "running"))];
        transcript.Apply([Open(Answer(1, todos))]);
        Assert.Equal("Adding to-dos · 7 of 11", Line(transcript).Text);

        transcript = new TranscriptViewModel(new FakeTimeProvider());
        transcript.Apply([Open(Answer(1, Call("r1", "read", """{"path":"a.txt"}""", "running"), Call("r2", "read", """{"path":"b.txt"}""", "running"), Call("r3", "read", """{"path":"c.txt"}""", "running")))]);
        Assert.Equal("Reading 3 files", Line(transcript).Text);

        // While the model writes the calls, the next of the same tool is counted on.
        var time = new FakeTimeProvider();
        transcript = new TranscriptViewModel(time);
        transcript.Apply([Open()]);
        transcript.Activity(Id, TurnActivityStates.Drafting, "todo", 1, 40, "add");
        Assert.Equal("Adding to-dos", Line(transcript).Text);
        transcript.Activity(Id, TurnActivityStates.Drafting, "todo", 2, 40, "add");
        transcript.Activity(Id, TurnActivityStates.Drafting, "todo", 3, 40, "add");
        Assert.Equal("Adding to-dos · 3", Line(transcript).Text);
    }

    [Theory]
    [InlineData("src/game/main.js", "src/game/main.js")]
    [InlineData("C:/work/a-very-long-folder-name/another-very-long-folder-name/yet-another-folder/main.js", "C:/work/a-very-long-folder-name/another-very-long-folde…/main.js")]
    public void A_long_target_is_cut_in_the_middle_keeping_the_file_name(string target, string shown)
    {
        string cut = LivePhrases.Shorten(target);

        Assert.Equal(shown, cut);
        Assert.InRange(cut.Length, 1, LivePhrases.Longest);
    }

    [Fact]
    public void A_long_name_without_folders_keeps_its_start_and_its_end()
    {
        string name = string.Concat(Enumerable.Repeat("long-name-", 10)) + "end.js";

        string cut = LivePhrases.Shorten(name);

        Assert.Equal(LivePhrases.Longest, cut.Length);
        Assert.Equal((name[..31], name[^32..]), (cut[..31], cut[^32..]));
        Assert.Equal('…', cut[31]);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1_023, "")]
    [InlineData(1_024, "1 KB")]
    [InlineData(49_152, "48 KB")]
    [InlineData(1_310_720, "1.3 MB")]
    public void A_size_reads_as_a_person_says_it(long chars, string said) => Assert.Equal(said, LivePhrases.Size(chars));

    private static StatusBlock Line(TranscriptViewModel transcript) => Assert.Single(transcript.Blocks.OfType<StatusBlock>());

    private static TurnItem Open(params AnswerItem[] answers) => new(Id, 10, "Make a game.", false, answers, null, null);

    private static AnswerItem Answer(int request, params ToolCallItem[] calls) =>
        new(Id, request, string.Empty, false, string.Empty, false, [.. calls.Select(static call => call.Tool)], 10, 100, calls);

    private static ToolCallItem Call(string id, string tool, string arguments, string outcome) =>
        new(Id, id, tool, WorkWords.Argument(arguments, "path") ?? string.Empty, arguments, outcome, null);
}
