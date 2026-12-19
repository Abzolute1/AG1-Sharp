using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Design;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The model's thinking and the running line (row D-P8-117; the owner, 2026-12-05: "We can't have two thinks and two spinners." and "the
/// thinking reading window should be collapseable and uncollapsed"). While the line would only say that the model thinks and the turn's
/// reasoning arrives, the line is silent and the reasoning's header leads, from the line's own start, so the time goes on without a jump; in
/// every other state the line speaks as before. A reasoning block folds and unfolds from its header; a new one starts as the owner last left
/// one, a choice the desktop keeps; folded while it arrives, it has one line of its latest words. The events are test data, as the Host
/// sends them.
/// </summary>
public sealed class ThinkingFoldTests
{
    private const string Id = "trn_a";

    [Fact]
    public void The_line_is_silent_only_while_it_would_say_thinking_and_the_reasoning_arrives()
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Open()]);
        StatusBlock line = Line(transcript);
        Assert.False(line.IsHanded);

        // Waiting for the model: the line speaks.
        transcript.Activity(Id, TurnActivityStates.Waiting, string.Empty, 0, 0, null);
        Assert.Equal((LiveSource.Waiting, false), (line.Source, line.IsHanded));

        // The model thinks: the line still knows its words, but the reasoning's header says them.
        time.Advance(StatusBlock.MinShown);
        transcript.Thinking(Id, "Look at the notes first.");
        ThinkingBlock thought = transcript.Blocks.OfType<ThinkingBlock>().Single();
        Assert.Equal((LiveSource.Thinking, "Thinking", true), (line.Source, line.Text, line.IsHanded));
        Assert.Equal<DateTimeOffset?>(line.Since, thought.LeadSince);

        // More of it: still one place.
        time.Advance(TimeSpan.FromSeconds(3));
        transcript.Thinking(Id, " Then sort them.");
        Assert.True(line.IsHanded);
        Assert.Equal<DateTimeOffset?>(line.Since, thought.LeadSince);

        // Unfolded and followed to its end, its header leaves the view: the line says it, and comes back to the header with it.
        thought.Seen(false);
        Assert.Equal((LiveSource.Thinking, false, (DateTimeOffset?)null), (line.Source, line.IsHanded, thought.LeadSince));
        thought.Seen(true);
        Assert.Equal((true, (DateTimeOffset?)line.Since), (line.IsHanded, thought.LeadSince));

        // Quiet too long: the line says it waits, and the header no longer leads.
        time.Advance(StatusBlock.Quiet);
        line.Tick(time.GetUtcNow());
        Assert.Equal((LiveSource.Stalled, false, (DateTimeOffset?)null), (line.Source, line.IsHanded, thought.LeadSince));

        // Output again: the header leads again, from the same start.
        time.Advance(StatusBlock.MinShown);
        transcript.Thinking(Id, " And check the dates.");
        Assert.Equal((LiveSource.Thinking, true, (DateTimeOffset?)line.Since), (line.Source, line.IsHanded, thought.LeadSince));

        // An approval waits while it thinks: the line asks, the header does not lead.
        time.Advance(StatusBlock.MinShown);
        transcript.Ask("apr_1", open: true);
        Assert.Equal((LiveSource.Asking, false, (DateTimeOffset?)null), (line.Source, line.IsHanded, thought.LeadSince));
        time.Advance(StatusBlock.MinShown);
        transcript.Ask("apr_1", open: false);
        Assert.Equal((LiveSource.Thinking, true), (line.Source, line.IsHanded));

        // The model writes: the reasoning has ended, and the line speaks.
        time.Advance(StatusBlock.MinShown);
        transcript.Text(Id, "Sorted.");
        Assert.Equal((LiveSource.Answer, false, false, (DateTimeOffset?)null), (line.Source, line.IsHanded, thought.IsArriving, thought.LeadSince));
    }

    [Fact]
    public void Every_other_state_keeps_the_line_as_it_was()
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        var seen = new List<(LiveSource Source, bool Handed)>();
        void Then(Action happens)
        {
            time.Advance(StatusBlock.MinShown);
            happens();
            StatusBlock line = Line(transcript);
            line.Tick(time.GetUtcNow());
            seen.Add((line.Source, line.IsHanded));
        }

        Then(() => transcript.Apply([Open()]));
        Then(() => transcript.Activity(Id, TurnActivityStates.ServerAway, string.Empty, 0, 0, null));
        Then(() => transcript.Activity(Id, TurnActivityStates.Reading, string.Empty, 0, 0, null, 2_048, 8_192));
        Then(() => transcript.Activity(Id, TurnActivityStates.Waiting, string.Empty, 0, 0, null));
        Then(() => transcript.Thinking(Id, "Look first."));
        Then(() => transcript.Activity(Id, TurnActivityStates.Drafting, "write", 1, 2_048, "index.html"));
        Then(() => transcript.Tool(Id, new LiveToolItem("shell", "started", "dotnet test")));
        Then(() => transcript.Withdraw(Id));

        Assert.Equal(
            [
                (LiveSource.Working, false),
                (LiveSource.ServerAway, false),
                (LiveSource.Reading, false),
                (LiveSource.Waiting, false),
                (LiveSource.Thinking, true),
                (LiveSource.Drafting, false),
                (LiveSource.Running, false),
                (LiveSource.Retrying, false),
            ],
            seen);
    }

    [Fact]
    public void Words_that_wait_their_turn_after_the_reasoning_ended_never_say_thinking_twice()
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Open()]);
        StatusBlock line = Line(transcript);
        time.Advance(StatusBlock.MinShown);
        transcript.Thinking(Id, "Quick.");
        Assert.True(line.IsHanded);

        // The answer comes at once: its words wait to be shown, and meanwhile the line stays silent.
        transcript.Text(Id, "Done.");
        Assert.Equal((LiveSource.Thinking, true), (line.Source, line.IsHanded));
        Assert.NotNull(line.DueAt);
        time.Advance(StatusBlock.MinShown);
        line.Tick(time.GetUtcNow());
        Assert.Equal((LiveSource.Answer, "Writing", false), (line.Source, line.Text, line.IsHanded));
    }

    [Fact]
    public void A_reasoning_block_folds_and_unfolds_and_a_new_one_starts_as_the_owner_last_left_one()
    {
        var thoughts = new ThinkingFold();
        var transcript = new TranscriptViewModel(new FakeTimeProvider()) { Thoughts = thoughts };
        transcript.Apply([Open()]);
        transcript.Thinking(Id, "First thoughts.");
        ThinkingBlock first = transcript.Blocks.OfType<ThinkingBlock>().Single();
        Assert.False(first.IsExpanded);

        // While it arrives the header changes its window (row D-P8-123); once it has ended, its fold.
        transcript.Text(Id, "An answer.");
        first.Toggle();
        Assert.Equal((true, true), (first.IsExpanded, thoughts.Open));

        // It stays as the owner left it; the next reasoning starts unfolded.
        transcript.Thinking(Id, "Second thoughts.");
        ThinkingBlock second = transcript.Blocks.OfType<ThinkingBlock>().Last();
        Assert.NotSame(first, second);
        Assert.Equal((true, false, true), (first.IsExpanded, first.IsArriving, second.IsExpanded));

        // Folded again once it ended: the next starts folded, the ones on screen stay as they are.
        transcript.Text(Id, "More.");
        second.Toggle();
        transcript.Thinking(Id, "Third thoughts.");
        ThinkingBlock third = transcript.Blocks.OfType<ThinkingBlock>().Last();
        Assert.Equal((false, true, false, false), (thoughts.Open, first.IsExpanded, second.IsExpanded, third.IsExpanded));
        first.Toggle();
        Assert.Equal((false, false), (first.IsExpanded, thoughts.Open));
    }

    [Fact]
    public void Folded_while_it_arrives_it_shows_one_line_of_its_latest_words()
    {
        var transcript = new TranscriptViewModel(new FakeTimeProvider());
        transcript.Apply([Open()]);
        transcript.Thinking(Id, "The owner wants a drawing.\n\nI will start with the sun");
        ThinkingBlock thought = transcript.Blocks.OfType<ThinkingBlock>().Single();
        Assert.Equal("The owner wants a drawing. I will start with the sun", thought.Latest);

        string longer = string.Concat(Enumerable.Repeat(" and then the planets in their orbits\n", 20)) + "and last the stars";
        transcript.Thinking(Id, longer);

        Assert.StartsWith("…", thought.Latest, StringComparison.Ordinal);
        Assert.DoesNotContain("  ", thought.Latest, StringComparison.Ordinal);
        Assert.EndsWith("and last the stars", thought.Latest, StringComparison.Ordinal);
        Assert.InRange(thought.Latest.Length, 1, ThinkingBlock.LatestLength + 1);
        Assert.DoesNotContain('\n', thought.Latest);
        Assert.Equal(thought.Text.Length, "The owner wants a drawing.\n\nI will start with the sun".Length + longer.Length);
    }

    [Fact]
    public void The_owners_fold_is_kept_with_the_desktops_other_view_choices()
    {
        string file = Path.Combine(Path.GetTempPath(), "ag1s-thinking-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)), "preferences.txt");
        try
        {
            DisplayPreferences first = DisplayPreferences.Load(file);
            Assert.False(first.ThinkingOpen);
            Assert.False(first.ThinkingHidden);
            first.ThinkingHidden = true;
            first.ThinkingOpen = true;

            DisplayPreferences read = DisplayPreferences.Load(file);
            Assert.True(read.ThinkingOpen);
            Assert.True(read.ThinkingHidden);
            read.ThinkingHidden = false;
            Assert.False(DisplayPreferences.Load(file).ThinkingHidden);
            Assert.Contains("thinking.open=True", File.ReadAllText(file), StringComparison.Ordinal);
            read.ThinkingOpen = false;
            Assert.False(DisplayPreferences.Load(file).ThinkingOpen);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    [Fact]
    public void Hiding_thinking_removes_live_and_recorded_text_and_showing_it_reuses_the_same_history()
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        var first = new AnswerItem("trn_old", 1, "First answer.", false, "Earlier thinking.", false, [], 10, 1_000);
        var history = new TurnItem("trn_old", 1, "First prompt.", false, [first], Ag1.Contracts.Events.TurnOutcome.EndTurn, 5);
        transcript.Apply([history, Open()]);
        AnswerBlock answer = Assert.Single(transcript.Blocks.OfType<AnswerBlock>());
        time.Advance(StatusBlock.MinShown);
        transcript.Thinking(Id, "Working through ");
        Assert.Equal(2, transcript.Blocks.OfType<ThinkingBlock>().Count());

        transcript.Thoughts.Hidden = true;
        transcript.RefreshThinking();
        transcript.Thinking(Id, "the problem.");
        StatusBlock line = Line(transcript);
        Assert.Equal(("Thinking", false), (line.Text, line.IsHanded));
        Assert.Empty(transcript.Blocks.OfType<ThinkingBlock>());
        Assert.Same(answer, Assert.Single(transcript.Blocks.OfType<AnswerBlock>()));
        Assert.Same(history, transcript.Turns[0].Record);

        transcript.Thoughts.Hidden = false;
        transcript.RefreshThinking();
        Assert.Collection(transcript.Blocks.OfType<ThinkingBlock>(),
            static old => Assert.Equal("Earlier thinking.", old.Text),
            static live => Assert.Equal("Working through the problem.", live.Text));
        Assert.Same(line, Line(transcript));
        Assert.True(line.IsHanded);
    }

    [Fact]
    public void A_hidden_session_does_not_add_thinking_to_the_tree_after_reloading_or_when_text_follows()
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time) { Thoughts = new ThinkingFold { Hidden = true, Open = true } };
        transcript.Apply([Open()]);
        time.Advance(StatusBlock.MinShown);
        transcript.Thinking(Id, "Hidden.");
        Assert.Equal(("Thinking", false), (Line(transcript).Text, Line(transcript).IsHanded));
        transcript.Text(Id, "Visible.");
        Assert.Empty(transcript.Blocks.OfType<ThinkingBlock>());
        var answer = new AnswerItem(Id, 1, "Visible.", false, "Hidden.", false, [], 4, 500);
        transcript.Apply([Open() with { Answers = [answer], Outcome = Ag1.Contracts.Events.TurnOutcome.EndTurn, EndedSeq = 12 }]);
        Assert.Empty(transcript.Blocks.OfType<ThinkingBlock>());
        Assert.Equal("Visible.", Assert.Single(transcript.Blocks.OfType<AnswerBlock>()).Document.ToString());
        Assert.Empty(transcript.Blocks.OfType<StatusBlock>());
    }

    private static StatusBlock Line(TranscriptViewModel transcript) => Assert.Single(transcript.Blocks.OfType<StatusBlock>());

    private static TurnItem Open() => new(Id, 10, "Sort the notes.", false, [], null, null);
}
