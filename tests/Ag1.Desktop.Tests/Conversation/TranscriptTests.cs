using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The transcript's one model (v11 stage B; audit D1, D2, D14): what streams and what the Host recorded are the same blocks,
/// changed in place; what the reader opened or closed stays so through every read of the Host; and a long session costs only
/// what changed. The turns are test data, built by hand as <c>conversation.read</c> and the events would give them.
/// </summary>
public sealed class TranscriptTests
{
    private const string Id = "trn_a";

    [Fact]
    public void A_streamed_answer_its_calls_and_the_Hosts_later_words_of_them_are_the_same_blocks()
    {
        var time = new FakeTimeProvider();
        var transcript = new TranscriptViewModel(time);
        transcript.Apply([Open()]);
        int changes = 0;
        transcript.Blocks.CollectionChanged += (_, _) => changes++;

        transcript.Text(Id, "Let me ");
        AnswerBlock streamed = transcript.Blocks.OfType<AnswerBlock>().Single();
        int afterFirst = changes;
        transcript.Text(Id, "look.");

        // A chunk that goes on from the last is appended to its block: the list does not change.
        Assert.Equal(afterFirst, changes);
        Assert.Equal(("Let me look.", "conversation.live"), (streamed.Document.ToString(), streamed.AutomationPrefix));

        // A call that only runs has nothing done to say: its group draws no row, and the live line says what runs once "Writing" was
        // on screen long enough to be read.
        time.Advance(StatusBlock.MinShown);
        transcript.Tool(Id, new LiveToolItem("read", "started", "a.md"));
        Assert.Empty(transcript.Blocks.OfType<WorkBlock>());
        Assert.Equal("Reading a.md", transcript.Blocks.OfType<StatusBlock>().Single().Text);
        transcript.Apply([Open(Answer(1, "Let me look.", Call("c1", "read", "a.md", "running")))]);
        Assert.Same(streamed, transcript.Blocks.OfType<AnswerBlock>().Single());
        Assert.Empty(transcript.Blocks.OfType<WorkBlock>());

        // Once it is done the group shows, folded; the reader opens it while the turn runs.
        transcript.Tool(Id, new LiveToolItem("read", "done", string.Empty));
        WorkBlock work = transcript.Blocks.OfType<WorkBlock>().Single();
        WorkRow row = Assert.Single(work.Rows);
        Assert.Equal(("Read a.md", false, $"conversation.call.{Id}.c1"), (work.Summary, work.IsExpanded, row.AutomationId));
        work.Toggle();

        // The next request streams, then the turn ends: its words are the streamed block, the group and its row are the same ones,
        // and the reader's choice stands.
        transcript.Text(Id, "It is short.");
        AnswerBlock last = transcript.Blocks.OfType<AnswerBlock>().Last();
        transcript.Apply([Ended(Answer(1, "Let me look.", Call("c1", "read", "a.md", "done")), Answer(2, "It is short."))]);

        Assert.Equal([typeof(PromptBlock), typeof(AnswerBlock), typeof(WorkBlock), typeof(AnswerBlock)], transcript.Blocks.Select(static block => block.GetType()));
        Assert.Same(last, transcript.Blocks[3]);
        Assert.Same(work, transcript.Blocks[2]);
        Assert.Same(row, Assert.Single(work.Rows));
        Assert.Equal(("It is short.", true, $"conversation.answer.{Id}.2"), (last.Document.ToString(), last.HasActions, last.AutomationPrefix));
        Assert.Equal(($"conversation.answer.{Id}.1", false), (streamed.AutomationPrefix, streamed.HasActions));
        Assert.True(work.IsExpanded);
        Assert.Null(transcript.Open);
    }

    [Fact]
    public void A_block_the_reader_opened_stays_open_when_its_ended_turn_is_read_again()
    {
        var transcript = new TranscriptViewModel(new FakeTimeProvider());
        TurnItem turn = Ended(Answer(1, string.Empty, Call("c1", "read", "a.md", "done")), Answer(2, "Done.") with { Thinking = "Short.", ThinkingTruncated = false });
        transcript.Apply([turn]);
        WorkBlock work = transcript.Blocks.OfType<WorkBlock>().Single();
        ThinkingBlock thought = transcript.Blocks.OfType<ThinkingBlock>().Single();
        Assert.Equal((false, false), (work.IsExpanded, thought.IsExpanded));

        work.Toggle();
        thought.Toggle();
        int changes = 0;
        transcript.Blocks.CollectionChanged += (_, _) => changes++;
        transcript.Apply([turn with { Answers = [.. turn.Answers] }]);
        Assert.Equal(0, changes);
        transcript.Apply([turn, Open() with { TurnId = "trn_b", Seq = 30 }]);

        Assert.Equal((true, true), (work.IsExpanded, thought.IsExpanded));
        Assert.Same(work, transcript.Blocks.OfType<WorkBlock>().First());
    }

    [Fact]
    public void A_text_the_Hosts_last_step_already_holds_is_not_shown_twice_and_a_resync_lets_the_stream_go()
    {
        var transcript = new TranscriptViewModel(new FakeTimeProvider());
        transcript.Apply([Open()]);
        transcript.Thinking(Id, "Weigh");
        transcript.Text(Id, "All");

        // The Host's words were read after the step ended but before its end event: the stream's text is that step's, shown once.
        transcript.Apply([Open(Answer(1, "All done.") with { Thinking = "Weighing." })]);
        Assert.Equal(["All done."], transcript.Blocks.OfType<AnswerBlock>().Select(static text => text.Document.ToString()), StringComparer.Ordinal);
        Assert.Equal("Weighing.", transcript.Blocks.OfType<ThinkingBlock>().Single().Text);

        transcript.Text("trn_b", "Half a");
        transcript.DropStream();
        Assert.DoesNotContain(transcript.Turns, static turn => string.Equals(turn.TurnId, "trn_b", StringComparison.Ordinal));
        Assert.All(transcript.Blocks, static block => Assert.NotEqual("trn_b", block.TurnId, StringComparer.Ordinal));
    }

    [Fact]
    public void Late_pieces_after_a_resync_cannot_restart_a_recorded_answer_but_the_next_step_still_streams()
    {
        var transcript = new TranscriptViewModel(new FakeTimeProvider());
        transcript.Apply([Open()]);
        transcript.Text(Id, "Fir");
        transcript.DropStream();
        transcript.Apply([Open(Answer(1, "First.", Call("c1", "read", "a.md", "running")) with { Thinking = "Ready." })]);

        // The journal reply arrived before the tail of the overflowed text queue.
        transcript.Thinking(Id, "dy.");
        transcript.Text(Id, "st.");
        Assert.Empty(transcript.Open!.Live.Entries);
        Assert.Equal("First.", transcript.Blocks.OfType<AnswerBlock>().Single().Document.ToString());
        Assert.Equal("Ready.", transcript.Blocks.OfType<ThinkingBlock>().Single().Text);

        transcript.Tool(Id, new LiveToolItem("read", "started", "a.md"));
        transcript.Tool(Id, new LiveToolItem("read", "done", string.Empty));
        transcript.Thinking(Id, "Next.");
        transcript.Text(Id, "Second.");
        Assert.Equal(["First.", "Second."], transcript.Blocks.OfType<AnswerBlock>().Select(static block => block.Document.ToString()), StringComparer.Ordinal);
        Assert.Equal(["Ready.", "Next."], transcript.Blocks.OfType<ThinkingBlock>().Select(static block => block.Text), StringComparer.Ordinal);
    }

    [Fact]
    public void A_notice_shows_at_the_end_and_the_next_good_read_takes_it_away()
    {
        var transcript = new TranscriptViewModel(new FakeTimeProvider());
        transcript.Apply([Ended(Answer(1, "One."))]);

        transcript.Notice("The background service could not read this conversation again: busy");
        Assert.IsType<NoticeBlock>(transcript.Blocks[^1]);
        transcript.Apply([Ended(Answer(1, "One.")), Ended(Answer(1, "Two.")) with { TurnId = "trn_b", Seq = 20 }]);
        Assert.IsType<NoticeBlock>(transcript.Blocks[^1]);
        transcript.Notice(null);

        Assert.False(transcript.HasNotice);
        Assert.Equal(["One.", "Two."], transcript.Blocks.OfType<AnswerBlock>().Select(static text => text.Document.ToString()), StringComparer.Ordinal);
    }

    [Fact]
    public void A_session_of_five_hundred_turns_costs_only_what_changes()
    {
        var transcript = new TranscriptViewModel(new FakeTimeProvider());
        int changes = 0;
        transcript.Blocks.CollectionChanged += (_, _) => changes++;

        // Five hundred turns, read twenty at a time from the newest, as "Show earlier turns" reads them.
        for (int page = 24; page >= 0; page--)
        {
            transcript.Apply([.. Enumerable.Range(page * 20, 20).Select(Numbered)]);
        }

        Assert.Equal((500, 1_500), (transcript.Turns.Count, transcript.Blocks.Count));
        Assert.Equal(["Question 0.", "Question 1."], transcript.Blocks.OfType<PromptBlock>().Take(2).Select(static prompt => prompt.Text), StringComparer.Ordinal);

        // The Host's words of the newest twenty, read again unchanged, change nothing.
        int loaded = changes;
        transcript.Apply([.. Enumerable.Range(480, 20).Select(Numbered)]);
        Assert.Equal(loaded, changes);

        // A new turn streams 2,000 chunks, some 20,000 characters: the list changes when its blocks first appear, never per chunk.
        transcript.Apply([Open() with { TurnId = "trn_new", Seq = 10_000 }]);
        int opened = changes;
        long started = TimeProvider.System.GetTimestamp();
        for (int chunk = 0; chunk < 2_000; chunk++)
        {
            transcript.Text("trn_new", chunk % 40 == 39 ? "end.\n\n" : "word word ");
        }

        TimeSpan elapsed = TimeProvider.System.GetElapsedTime(started);
        Assert.Equal(1, changes - opened);
        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"2,000 chunks took {elapsed}.");
        Assert.True(transcript.Blocks.OfType<AnswerBlock>().Last().Document.Blocks.Count >= 50);
    }

    private static TurnItem Open(params AnswerItem[] answers) => new(Id, 10, "Look at a.md.", false, answers, null, null);

    private static TurnItem Ended(params AnswerItem[] answers) => new(Id, 10, "Look at a.md.", false, answers, TurnOutcome.EndTurn, 19, 4_000);

    private static TurnItem Numbered(int index) => new(
        string.Create(CultureInfo.InvariantCulture, $"trn_{index:D5}"),
        index * 10,
        string.Create(CultureInfo.InvariantCulture, $"Question {index}."),
        false,
        [Answer(1, string.Empty, Call("c1", "read", "a.md", "done")), Answer(2, string.Create(CultureInfo.InvariantCulture, $"Answer {index}, with **some** words."))],
        TurnOutcome.EndTurn,
        (index * 10) + 9,
        1_000);

    private static AnswerItem Answer(int request, string text, params ToolCallItem[] calls) =>
        new(Id, request, text, false, string.Empty, false, [.. calls.Select(static call => call.Tool)], 10, 100, calls);

    private static ToolCallItem Call(string id, string tool, string summary, string outcome) => new(Id, id, tool, summary, "{}", outcome, null);
}
