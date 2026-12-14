using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// A turn laid out in the order things happened, its calls in groups under one line, in five levels (plan revision 77, design notes C22; v11 stage B). The items are
/// test data, built by hand as <c>conversation.read</c> would give them.
/// </summary>
public sealed class TurnWorkTests
{
    [Fact]
    public void A_turn_of_one_answer_and_no_tools_is_its_prompt_and_its_text_with_the_turns_actions()
    {
        var blocks = Laid(Turn([Said("Hello.")], ended: true));

        Assert.Collection(
            blocks,
            static block => Assert.Equal("Q", Assert.IsType<PromptBlock>(block).Text),
            static block => Assert.Equal(("Hello.", true, "conversation.answer.trn_a.1"), (Assert.IsType<AnswerBlock>(block).Document.ToString(), ((AnswerBlock)block).HasActions, ((AnswerBlock)block).AutomationPrefix)));
    }

    [Fact]
    public void An_ended_turns_calls_fold_under_one_line_with_its_time_and_levels_and_its_answer_follows()
    {
        AnswerItem first = Step(1, ("c1", "done", "complete"), ("c2", "done", "notice"));
        AnswerItem second = Step(2, ("c3", "failed", "failed"), ("c4", "denied", null));
        AnswerItem answer = Said("Done.") with { Request = 3 };
        var turn = Turn([first, second, answer], ended: true) with { ElapsedMs = 63_400 };

        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var blocks = Laid(turn);

            // Two steps that only called tools are one run of calls: one group, folded once the turn ended, the answer after it.
            Assert.Equal([typeof(PromptBlock), typeof(WorkBlock), typeof(AnswerBlock)], blocks.Select(static block => block.GetType()));
            var work = (WorkBlock)blocks[1];
            // What did not succeed is said by kind and, where the Host gave one, its reason; never "did not finish" and never a code.
            const string Line = "Worked for 1 min · read a.txt, a file could not be read, a file could not be read: not allowed";
            Assert.Equal(Line, work.Summary);
            Assert.False(work.IsExpanded);
            Assert.Equal(Line + " · 4 steps", work.AutomationName);
            Assert.Equal("conversation.work.trn_a", work.AutomationId);
            Assert.Equal(["", "Nothing found", "Failed", "Not allowed"], work.Rows.Select(static row => row.State), StringComparer.Ordinal);
            Assert.All(work.Rows, static row => Assert.Equal("Read a.txt", row.Text));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void An_open_turn_keeps_its_work_folded_says_what_runs_once_and_text_between_calls_starts_another_group()
    {
        AnswerItem looking = Said("Looking.") with { Tools = ["read"], Calls = [Call("c1", "done", "complete")] };
        AnswerItem running = Said("Now the other one.") with { Request = 2, Tools = ["read"], Calls = [Call("c2", "running", null)] };

        var blocks = Laid(Turn([looking, running], ended: false));

        // The groups stay folded while the turn runs (the owner, 2026-12-04; the old "open while its turn runs" is gone). The second
        // group has nothing done to say, so it draws no row: what runs is said once, by the live line at the end of the turn.
        Assert.Equal([typeof(PromptBlock), typeof(AnswerBlock), typeof(WorkBlock), typeof(AnswerBlock), typeof(StatusBlock)], blocks.Select(static block => block.GetType()));
        WorkBlock done = Assert.Single(blocks.OfType<WorkBlock>());
        Assert.Equal(("conversation.work.trn_a", false), (done.AutomationId, done.IsExpanded));

        // The group that ended says what it did; its time is under the threshold, so it is not said.
        Assert.Equal("Read a.txt", done.Summary);
        Assert.Equal("Reading a.txt", ((StatusBlock)blocks[4]).Text);
        Assert.Equal(["conversation.live.1", "conversation.live"], blocks.OfType<AnswerBlock>().Select(static text => text.AutomationPrefix), StringComparer.Ordinal);
    }

    [Fact]
    public void A_group_the_reader_opened_stays_open_while_the_turn_runs_and_after_it_ends()
    {
        AnswerItem looking = Said("Looking.") with { Tools = ["read"], Calls = [Call("c1", "done", "complete")] };
        AnswerItem more = looking with { Calls = [Call("c1", "done", "complete"), Call("c2", "running", null)] };
        var transcript = new TranscriptViewModel(TimeProvider.System);
        transcript.Apply([Turn([looking], ended: false)]);
        WorkBlock work = Assert.Single(transcript.Blocks.OfType<WorkBlock>());
        Assert.False(work.IsExpanded);

        work.Toggle();
        transcript.Apply([Turn([more], ended: false)]);
        Assert.Same(work, Assert.Single(transcript.Blocks.OfType<WorkBlock>()));
        Assert.True(work.IsExpanded);

        transcript.Apply([Turn([more with { Calls = [Call("c1", "done", "complete"), Call("c2", "done", "complete")] }], ended: true)]);
        Assert.True(Assert.Single(transcript.Blocks.OfType<WorkBlock>()).IsExpanded);
    }

    [Theory]
    [InlineData(400, "1s")]
    [InlineData(4_400, "4s")]
    [InlineData(59_600, "1 min")]
    [InlineData(63_400, "1 min")]
    [InlineData(3_723_000, "1 h 2 min")]
    public void A_time_is_said_in_seconds_minutes_or_hours(long milliseconds, string said) =>
        Assert.Equal(said, TurnItem.Duration(milliseconds));

    [Theory]
    [InlineData("done", "complete", null, "complete", "", "")]
    [InlineData("done", "notice", "No line matched.", "notice", "Notice", "No line matched.")]
    [InlineData("done", "unavailable", "Search unavailable: DuckDuckGo asked for a human check.", "unavailable", "Unavailable", "Search unavailable: DuckDuckGo asked for a human check.")]
    [InlineData("failed", "attention", "AG1-TOL-005", "attention", "Needs attention", "Failed: took too long")]
    [InlineData("failed", "failed", "AG1-PTH-005", "failed", "Failed", "Failed: no such file")]
    [InlineData("failed", null, "AG1-PTH-005", "failed", "Failed", "Failed: no such file")]
    [InlineData("failed", null, "AG1-XYZ-999", "failed", "Failed", "Failed")]
    [InlineData("denied", null, "no", "attention", "Needs attention", "Not allowed: no")]
    [InlineData("notRun", null, null, "notice", "Notice", "Not run: the turn ended first")]
    [InlineData("running", null, null, "", "", "")]
    public void A_call_has_its_level_in_words_and_its_note_under_it(string outcome, string? level, string? detail, string kind, string word, string note)
    {
        var call = new ToolCallItem("trn_a", "c1", "grep", "x", "{}", outcome, detail, Level: level);

        Assert.Equal((kind, word, note, note.Length > 0), (call.Kind, call.KindWord, call.NoteLine, call.HasNote));
        Assert.Equal(note.Length > 0 ? $"{call.Line}. {word}: {note}" : call.Line, call.AccessibleName);
    }

    [Fact]
    public void A_listing_of_the_root_names_the_workspace()
    {
        Assert.Equal(("Listing the workspace…", "Listed the workspace", "Listed src"), (ToolPhrases.Running("ls", string.Empty), ToolPhrases.Done("ls", string.Empty), ToolPhrases.Done("ls", "src")));
        Assert.Equal("Read", ToolPhrases.Done("read", string.Empty));
    }

    private static System.Collections.ObjectModel.ObservableCollection<TranscriptBlock> Laid(TurnItem turn)
    {
        var transcript = new TranscriptViewModel(TimeProvider.System);
        transcript.Apply([turn]);
        return transcript.Blocks;
    }

    private static TurnItem Turn(IReadOnlyList<AnswerItem> answers, bool ended) =>
        new("trn_a", 1, "Q", false, answers, ended ? TurnOutcome.EndTurn : null, ended ? 9 : null);

    private static AnswerItem Said(string text) => new("trn_a", 1, text, false, string.Empty, false, [], 1, 1);

    private static AnswerItem Step(int request, params (string Id, string Outcome, string? Level)[] calls) =>
        new("trn_a", request, string.Empty, false, string.Empty, false, [.. calls.Select(static _ => "read")], 1, 1, [.. calls.Select(static call => Call(call.Id, call.Outcome, call.Level))]);

    private static ToolCallItem Call(string id, string outcome, string? level) => new("trn_a", id, "read", "a.txt", "{}", outcome, null, Level: level);
}
