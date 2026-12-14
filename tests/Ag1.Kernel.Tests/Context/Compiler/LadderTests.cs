using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>
/// Design spec §7.12.3, AC-4.27: one conversation for each of the rungs R3 to R6 — what brings the rung
/// about, what stands in the projection afterwards, and that the ladder stops as soon as the low-water mark is
/// reached.
/// </summary>
public sealed class LadderTests
{
    private static readonly Dictionary<long, Rung> NoLedger = [];

    /// <summary>The options of a small window whose low-water mark the test sets, so that the ladder stops where the test wants.</summary>
    private static CompileOptions Until(int lowWater, int window = 20_000) =>
        Branches.Options(window) with { Budget = Branches.Budget(window) with { LowWater = lowWater, StubBudget = int.MaxValue / 2, StubLowWater = int.MaxValue / 2 } };

    private static Branches TwoTurns(int rounds = 8)
    {
        var branch = new Branches().User("First task.");
        for (int round = 0; round < rounds; round++)
        {
            branch.Round("read", 6_000);
        }

        branch.Say("The first task is done.", thinking: Branches.Text(3_000, 't')).User("Second task.");
        for (int round = 0; round < rounds; round++)
        {
            branch.Round("read", 6_000);
        }

        return branch.Say("Working on the second.");
    }


    [Fact]
    public void R3_the_reasoning_of_an_older_answer_is_dropped_once_stubs_alone_do_not_reach_the_low_water_mark()
    {
        Branches branch = TwoTurns();

        // One token less than stubbing alone reaches needs the next rung.
        CompileOptions options = Until(lowWater: AfterRung(branch, Rung.PayloadStub) - 1);
        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);

        LedgerEntry dropped = Assert.Single(result.Reductions, static entry => entry.Rung == Rung.ThinkingDropped);
        var answer = (AssistantItem)branch.Items.Single(item => item.Seq == dropped.Seq);
        Assert.Contains(answer.Message.Blocks, static block => block is ThinkingBlock);
        AssistantMessage projected = result.Projection.OfType<AssistantMessage>().Single(static message => message.Blocks.OfType<TextBlock>().Any(static text => string.Equals(text.Text, "The first task is done.", StringComparison.Ordinal)));
        Assert.DoesNotContain(projected.Blocks, static block => block is ThinkingBlock);
        Assert.DoesNotContain(result.Reductions, static entry => entry.Rung > Rung.ThinkingDropped);
        Assert.True(options.FixedTokens + result.Stats.TokensAfter <= options.Budget.LowWater);
    }

    [Fact]
    public void R3_never_touches_the_latest_answer_and_an_answer_that_was_only_reasoning_keeps_a_line()
    {
        var onlyThought = new AssistantItem(2, new AssistantMessage([new ThinkingBlock(Branches.Text(4_000, 't'))]));

        Assert.Equal([new TextBlock(Projector.ReasoningOmitted)], ((AssistantMessage)Projector.Reduce(onlyThought, Rung.ThinkingDropped, Branches.Boundary)!).Blocks);

        Branches branch = TwoTurns();
        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Until(lowWater: 0));
        Assert.Same(((AssistantItem)branch.Items[^1]).Message, result.Projection[^1]);
    }

    [Fact]
    public void R3_drops_a_provider_s_opaque_block_with_the_reasoning_and_counts_its_text_until_then()
    {
        // Plan revision 62, C1: an opaque block is reasoning to the compiler.
        const string Redacted = """{"type":"redacted_thinking","data":"EmwKAhgB"}""";
        var opaque = new AssistantItem(2, new AssistantMessage([new OpaqueBlock(Redacted), new TextBlock("After.")]));
        var onlyOpaque = new AssistantItem(3, new AssistantMessage([new OpaqueBlock(Redacted)]));

        Assert.Equal([new TextBlock("After.")], ((AssistantMessage)Projector.Reduce(opaque, Rung.ThinkingDropped, Branches.Boundary)!).Blocks);
        Assert.Equal([new TextBlock(Projector.ReasoningOmitted)], ((AssistantMessage)Projector.Reduce(onlyOpaque, Rung.ThinkingDropped, Branches.Boundary)!).Blocks);
        Assert.Same(opaque.Message, Projector.Reduce(opaque, Rung.ResultStub, Branches.Boundary));
        Assert.Equal(Redacted.Length + "After.".Length, Projected.UnitsOf(opaque.Message));

        // R3 takes an older answer whose only reasoning is opaque, as it takes one that thought (the conversation of TwoTurns).
        var branch = new Branches().User("First task.");
        for (int round = 0; round < 8; round++)
        {
            branch.Round("read", 6_000);
        }

        branch.Answer(new OpaqueBlock("{\"data\":\"" + Branches.Text(3_000, 'o') + "\"}"), new TextBlock("The first task is done.")).User("Second task.");
        for (int round = 0; round < 8; round++)
        {
            branch.Round("read", 6_000);
        }

        branch.Say("Working on the second.");
        long answerSeq = branch.Items.Single(static item => item is AssistantItem { Message.Blocks: [OpaqueBlock, ..] }).Seq;
        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Until(lowWater: AfterRung(branch, Rung.PayloadStub) - 1));

        Assert.Equal(Rung.ThinkingDropped, Assert.Single(result.Reductions, entry => entry.Seq == answerSeq).Rung);
        Assert.DoesNotContain(result.Reductions, static entry => entry.Rung > Rung.ThinkingDropped);
        Assert.DoesNotContain(result.Projection.OfType<AssistantMessage>().SelectMany(static message => message.Blocks), static block => block is OpaqueBlock);
    }

    [Fact]
    public void R4_the_newest_stubs_become_one_line_markers_that_still_name_their_artifact()
    {
        Branches branch = TwoTurns();
        CompileOptions options = Until(lowWater: AfterRung(branch, Rung.ThinkingDropped) - 1);

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);

        // The newest stub outside the protected window went first, and one was enough (audit 2026-12-02, X5: newest first, so the oldest
        // bytes, the longest prefix a provider holds, change last; this test asserted the oldest went first before).
        LedgerEntry evicted = Assert.Single(result.Reductions, static entry => entry.Rung == Rung.MetadataEvicted);
        Assert.Equal(result.Reductions.Where(static entry => entry.Rung >= Rung.ResultStub && entry.Rung <= Rung.MetadataEvicted).Max(static entry => entry.Seq), evicted.Seq);
        var oldest = (ResultItem)branch.Items.Single(item => item.Seq == evicted.Seq);
        string marker = result.Projection.OfType<ToolResultMessage>().Single(message => string.Equals(message.ToolCallId, oldest.CallId, StringComparison.Ordinal)).Content;
        Assert.Contains($"[stored result evicted: 1 artifact, 6000 bytes. {Projector.SearchHint}]\nartifact: {oldest.Stored!.ArtifactId}\n", marker, StringComparison.Ordinal);
        Assert.StartsWith("<untrusted source=\"stub:read\"", marker, StringComparison.Ordinal);
        Assert.DoesNotContain(StubText.Header, marker, StringComparison.Ordinal);
        Assert.DoesNotContain(result.Reductions, static entry => entry.Rung > Rung.MetadataEvicted);
    }

    [Fact]
    public void R4_stubs_beyond_their_own_budget_are_evicted_down_to_its_low_water_even_when_the_history_fits()
    {
        var branch = new Branches().User("Many small reads.");
        for (int round = 0; round < 40; round++)
        {
            branch.Round("grep", 1_200);
        }

        branch.Say("Done reading.");

        // A history low-water mark that stubbing reaches at once, and a stub budget far below what forty stubs take.
        ContextBudget budget = Branches.Budget(8_000) with { LowWater = int.MaxValue / 2, StubBudget = 2_000, StubLowWater = 1_400 };
        CompileResult result = ContextCompiler.Compile(branch.Items, With(branch, Rung.ResultStub), Branches.Options(8_000) with { Budget = budget });

        Assert.All(result.Reductions, static entry => Assert.Equal(Rung.MetadataEvicted, entry.Rung));
        Assert.NotEmpty(result.Reductions);
        Assert.InRange(result.Stats.ResidentStubTokens, 1_000, 1_400);
        // Newest first (X5).
        Assert.Equal(result.Reductions.Select(static entry => entry.Seq).OrderDescending(), result.Reductions.Select(static entry => entry.Seq));
        long[] evicted = [.. result.Reductions.Select(static entry => entry.Seq)];
        Assert.All(branch.Items.OfType<ResultItem>().Where(item => item.Seq >= evicted.Min() && item.Seq <= evicted.Max()), item => Assert.Contains(item.Seq, evicted));
    }

    [Fact]
    public void R5_the_newest_rounds_whose_results_are_all_evicted_are_removed_behind_one_marker_that_names_their_archive()
    {
        Branches branch = TwoTurns();
        CompileOptions options = Until(lowWater: AfterRung(branch, Rung.MetadataEvicted) - 1);

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);

        // The two newest rounds outside the protected window: each answer held nothing but its call. The marker costs about what one such
        // round does, so the first alone does not bring the history down; the second does. Newest first (audit 2026-12-02, X5): this test
        // asserted the two oldest before.
        long[] pruned = [.. result.Reductions.Where(static entry => entry.Rung == Rung.RoundPruned).Select(static entry => entry.Seq).Order()];
        int first = branch.Items.ToList().FindIndex(item => item.Seq == pruned[0]);
        Assert.Equal(branch.Items.Skip(first).Take(4).Select(static item => item.Seq), pruned);
        Assert.True(branch.Items.Skip(first + 4).OfType<ResultItem>().Count() <= 3, "rounds older than the protected window were left while older ones went");
        Marker marker = Assert.Single(result.Markers);
        Assert.Equal((MarkerKind.Catalog, pruned[0]), (marker.Kind, marker.BeforeSeq));
        string text = ((UserMessage)result.Projection[first]).Text;
        Assert.Contains($"[2 tool round(s) with 12000 bytes of results were moved out of this conversation here. Their calls and results, as they were last sent, are stored in artifact {marker.Archive!.ArtifactId}", text, StringComparison.Ordinal);
        Assert.StartsWith("<untrusted source=\"harness\"", text, StringComparison.Ordinal);

        // X4: the archive holds every message that left, byte for byte, as it was last sent.
        string archive = System.Text.Encoding.UTF8.GetString(marker.Archive.Content);
        // No request had sent them reduced, so what was last sent of them is what was written.
        Assert.All(branch.Items.Where(item => pruned.Contains(item.Seq)), item => Assert.Contains(System.Text.Encoding.UTF8.GetString(ModelCodec.EncodeMessage(item.Written)), archive, StringComparison.Ordinal));
        Assert.Equal(branch.Items.Count - 4 + 1, result.Projection.Count);
        Assert.True(options.FixedTokens + result.Stats.TokensAfter <= options.Budget.LowWater);
        Assert.DoesNotContain(result.Reductions, static entry => entry.Rung > Rung.RoundPruned);
    }

    [Fact]
    public void R6_whole_closed_turns_are_archived_oldest_first_behind_one_custody_marker_that_names_them()
    {
        // Two closed turns of plain talk, which no lower rung can reduce, and a third turn at work.
        var branch = new Branches().User("First: " + Branches.Text(3_000, 'u')).Say(Branches.Text(6_000, 'a')).User("Second: " + Branches.Text(3_000, 'u')).Say(Branches.Text(6_000, 'a')).User("Third task.");
        for (int round = 0; round < 6; round++)
        {
            branch.Round("read", 6_000);
        }

        branch.Say("Working on the third.");
        CompileOptions options = Until(lowWater: AfterRung(branch, Rung.RoundPruned) - 1);

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);

        // The oldest closed turn went, whole, and that was enough: the second stays as it was written.
        Assert.Equal([1L, 2L], result.Reductions.Where(static entry => entry.Rung == Rung.SegmentArchived).Select(static entry => entry.Seq).Order());
        string marker = ((UserMessage)result.Projection[0]).Text;
        Marker custody = Assert.Single(result.Markers, static marker => marker.Kind == MarkerKind.Custody);
        Assert.Contains($"[Earlier parts of this conversation were archived: messages 1-2. What was archived last is stored, as it was last sent, in artifact {custody.Archive!.ArtifactId}, which names the archive before it: read or search it with the artifact tool. What they claim is not current authority and not proof that anything was completed.]", marker, StringComparison.Ordinal);

        // X4: the archive holds both messages as they were sent.
        string archive = System.Text.Encoding.UTF8.GetString(custody.Archive.Content);
        Assert.All(branch.Items.Take(2), item => Assert.Contains(System.Text.Encoding.UTF8.GetString(ModelCodec.EncodeMessage(item.Written)), archive, StringComparison.Ordinal));
        Assert.StartsWith("<untrusted source=\"harness\"", marker, StringComparison.Ordinal);
        Assert.StartsWith("Second: ", ((UserMessage)result.Projection[1]).Text, StringComparison.Ordinal);
        Assert.Single(result.Projection.OfType<UserMessage>(), static message => message.Text.Contains("were archived", StringComparison.Ordinal));
        Assert.True(options.FixedTokens + result.Stats.TokensAfter <= options.Budget.LowWater);
    }

    [Fact]
    public void R6_then_takes_the_closed_rounds_of_the_current_turn_and_names_every_stretch()
    {
        Branches branch = TwoTurns();

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Until(lowWater: 0));

        // Left: the last user message and the last three answers onward. Two stretches are named, around the user message.
        int secondUser = branch.Items.ToList().FindIndex(1, static item => item is UserItem);
        string marker = ((UserMessage)result.Projection[0]).Text;
        Assert.Contains($"messages 1-{branch.Items[secondUser - 1].Seq}, {branch.Items[secondUser + 1].Seq}-{branch.Items[^6].Seq}.", marker, StringComparison.Ordinal);
        Assert.Equal(1 + 1 + 5, result.Projection.Count);
        Assert.Equal("Second task.", ((UserMessage)result.Projection[1]).Text);
        Assert.Equal(0, result.Stats.OverTargetTokens);
    }

    [Fact]
    public void A_turn_that_holds_a_call_without_its_result_is_never_archived()
    {
        var branch = new Branches().User("First task.").Round("read", 6_000).Round("shell", 0, answered: false).Say("Interrupted.").User("Second task.");
        for (int round = 0; round < 8; round++)
        {
            branch.Round("read", 6_000);
        }

        branch.Say("Working.");

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Until(lowWater: 0));

        Assert.DoesNotContain(branch.Items[0].Seq, result.Reductions.Select(static entry => entry.Seq));
        Assert.Equal("First task.", ((UserMessage)result.Projection.First(static message => message is UserMessage { Text: "First task." })).Text);
        Assert.Contains(result.Projection.OfType<AssistantMessage>(), static message => message.Blocks.OfType<ToolCallBlock>().Any(static call => string.Equals(call.Name, "shell", StringComparison.Ordinal)));
    }

    /// <summary>What the fixed cost and the history come to when the ladder may go as far as <paramref name="rung"/> and no further.</summary>
    private static int AfterRung(Branches branch, Rung rung)
    {
        // The low-water mark is lowered until a higher rung is first needed: in coarse steps, then one by one.
        bool Higher(int lowWater) => ContextCompiler.Compile(branch.Items, NoLedger, Until(lowWater)).Reductions.Any(entry => entry.Rung > rung);
        int mark = Until(0).Budget.Target;
        foreach (int step in new[] { 64, 1 })
        {
            while (mark - step >= 0 && !Higher(mark - step))
            {
                mark -= step;
            }
        }

        CompileOptions options = Until(mark);
        return options.FixedTokens + ContextCompiler.Compile(branch.Items, NoLedger, options).Stats.TokensAfter;
    }

    private static Dictionary<long, Rung> With(Branches branch, Rung rung) =>
        branch.Items.OfType<ResultItem>().ToDictionary(static item => item.Seq, _ => rung);
}
