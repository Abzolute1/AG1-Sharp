using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Compaction;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>
/// Context virtualization pass 2A at the compiler (audit 2026-12-02): what each wire costs (V8), the working memory with its trigger and
/// margin (V13, X7), reasoning a provider requires back, the seams for pass 2B, and the parts of a summary request (V14).
/// </summary>
public sealed class PassTwoCompilerTests
{
    private static readonly Dictionary<long, Rung> NoLedger = [];

    [Fact]
    public void Local_tool_results_reserve_room_for_dense_numbers_before_calibration()
    {
        string identifiers = string.Concat(Enumerable.Repeat("id=123456789, ", 100));
        ContextBudget baseline = ContextBudget.From(new CompilerOptions(16_384));
        ContextBudget small = (baseline with { ReserveDenseDigits = true }).WithMarks(9_000, 6_000);
        Assert.Equal(identifiers.Length + 1_800, OpenAiCounter.LocalLiveState.ResultUnits(identifiers, small));
        Assert.Equal(identifiers.Length + 1_800, OpenAiCounter.LocalReplaying.ResultUnits(identifiers, small));
        Assert.Equal(identifiers.Length, OpenAiCounter.LocalLiveState.ResultUnits(identifiers, baseline));
        Assert.Equal(identifiers.Length, OpenAiCounter.Instance.ResultUnits(identifiers, small));
        Assert.Equal(300, OpenAiCounter.Local.ResultUnits(new string('a', 295) + "12345", small));
        Assert.Equal(23, OpenAiCounter.Local.ResultUnits(new string('7', 23), small));
    }

    [Theory]
    [InlineData(16_000, 4_096, 500, 11_404)]
    [InlineData(32_000, 8_192, 1_000, 22_808)]
    [InlineData(90_000, 8_192, 2_048, 75_600)]
    [InlineData(200_000, 32_768, 2_048, 165_184)]
    public void The_trigger_of_R7_is_the_lower_of_84_percent_of_the_window_and_what_fits_with_the_output_and_the_margin(int window, int output, int margin, int trigger)
    {
        (int target, int lowWater) = WorkingMemory.Marks(new CompilerOptions(window), output);
        var memory = new WorkingMemory(window, output, target, lowWater, WorkingMemory.DefaultMargin(window));

        Assert.Equal(margin, memory.Margin);
        Assert.Equal(trigger, memory.Trigger);
        Assert.True(memory.Trigger >= target, "the trigger is never below the target: a small window stubs, prunes and archives before it summarises");
        Assert.True(memory.Fits(window - output - margin));
        Assert.False(memory.Fits(window - output - margin + 1));
    }

    [Fact]
    public void The_margin_is_the_default_until_eight_pairs_then_the_95th_percentile_of_the_relative_error_over_the_room()
    {
        Assert.Equal(WorkingMemory.DefaultMargin(100_000), WorkingMemory.MarginFrom([.. Enumerable.Range(0, 7).Select(static _ => (1_000L, 1_100L))], 100_000, 10_000));

        // Twenty pairs that erred by 0 % to 19 % under: the nineteenth smallest error is 18 %, over the 90,000 tokens of room.
        (long, long)[] pairs = [.. Enumerable.Range(0, 20).Select(static at => (10_000L, 10_000L + (at * 100)))];
        Assert.Equal(16_200, WorkingMemory.MarginFrom(pairs, 100_000, 10_000));

        // Estimates that never erred under keep the floor, a sixty-fourth of the window and at most 512.
        Assert.Equal(512, WorkingMemory.MarginFrom([.. Enumerable.Range(0, 20).Select(static _ => (10_000L, 9_000L))], 100_000, 10_000));
        Assert.Equal(250, WorkingMemory.MarginFrom([.. Enumerable.Range(0, 20).Select(static _ => (10_000L, 9_000L))], 16_000, 4_096));
    }

    [Fact]
    public void Each_wire_counts_what_it_sends_of_an_answer_and_of_a_recorded_tail()
    {
        ContextBudget budget = Branches.Budget(200_000);
        string thought = Branches.Text(3_000, 't');
        var signed = new AssistantItem(2, new AssistantMessage([new ThinkingBlock(thought, "sig"), new TextBlock("ok")])) { OutputTokens = 5_000 };
        var unsigned = new AssistantItem(2, new AssistantMessage([new ThinkingBlock(thought), new TextBlock("ok")]));
        int visible = budget.EstimateTokens(2);

        // The OpenAI-compatible wire sends no reasoning back (V8), unless the provider requires it, and then as its text.
        Assert.Equal(visible, OpenAiCounter.Instance.Tokens(signed, signed.Message, null, budget));
        Assert.Equal(budget.EstimateTokens(2 + thought.Length), OpenAiCounter.Replaying.Tokens(unsigned, unsigned.Message, null, budget));

        // The Anthropic wire sends a signed block, which costs what the provider counted for it, never less than its text; an unsigned
        // block is not sent.
        Assert.Equal(visible + (5_000 - visible), AnthropicCounter.InTurn.Tokens(signed, signed.Message, null, budget));
        Assert.Equal(visible + budget.EstimateTokens(thought.Length), AnthropicCounter.InTurn.Tokens(signed with { OutputTokens = 10 }, signed.Message, null, budget));
        Assert.Equal(visible, AnthropicCounter.InTurn.Tokens(unsigned, unsigned.Message, null, budget));

        // A recorded tail costs nothing on the OpenAI-compatible wire; on Anthropic's, what changed since the tail before it in the turn.
        var first = new TailItem(3, new TailMessage("<harness-state>\nmode: interactive\n</harness-state>\n<todo>\n" + Branches.Text(900, 'o') + "\n</todo>"));
        var second = new TailItem(5, new TailMessage("<harness-state>\nmode: interactive\n</harness-state>\n<todo>\n" + Branches.Text(900, 'o') + "\n</todo>"));
        Assert.Equal(0, OpenAiCounter.Instance.Tokens(second, second.Message, first, budget));
        Assert.Equal(budget.EstimateTokens(TailText.Unchanged.Length), AnthropicCounter.InTurn.Tokens(second, second.Message, first, budget));
        Assert.Equal(budget.EstimateTokens(second.Message.Text.Length), AnthropicCounter.TurnScoped.Tokens(second, second.Message, first, budget));
        Assert.Equal(budget.EstimateTokens(second.Message.Text.Length), AnthropicCounter.InTurn.Tokens(second, second.Message, null, budget));
    }

    [Fact]
    public void Where_the_provider_requires_reasoning_back_no_rung_and_no_rebase_takes_it_off_an_answer_in_view()
    {
        Branches branch = TwoTurns();
        CompileOptions pressed = Branches.Options(20_000) with { Budget = Branches.Budget(20_000) with { LowWater = 0 }, ChangedFrom = 0 };

        CompileResult dropping = ContextCompiler.Compile(branch.Items, NoLedger, pressed);
        CompileResult keeping = ContextCompiler.Compile(branch.Items, NoLedger, pressed with { KeepsReasoning = true, Counter = OpenAiCounter.Replaying });

        Assert.Contains(dropping.Reductions, static entry => entry.Rung == Rung.ThinkingDropped);
        Assert.DoesNotContain(keeping.Reductions, static entry => entry.Rung == Rung.ThinkingDropped);
        Assert.All(keeping.Projection.OfType<AssistantMessage>().Where(static message => message.Blocks.OfType<TextBlock>().Any(static text => text.Text.StartsWith("The first", StringComparison.Ordinal))), static message => Assert.Contains(message.Blocks, static block => block is ThinkingBlock));
        Assert.True(WireCounter.RequiresReasoning(ProviderProfile.LocalDefault with { Reasoning = new ReasoningWire("reasoning_effort", ["high"], ReasoningReplay.ReasoningContentWithTools) }));
        Assert.False(WireCounter.RequiresReasoning(ProviderProfile.LocalDefault));
    }

    [Fact]
    public void The_compile_reports_what_is_outside_the_view_and_how_often_stubbed_content_was_read_back()
    {
        var branch = new Branches().User("Read and read again.");
        for (int round = 0; round < 6; round++)
        {
            branch.Round("read", 6_000);
        }

        string first = ((ResultItem)branch.Items[2]).Stored!.ArtifactId;
        using JsonDocument read = JsonDocument.Parse($$"""{"op":"read","id":"{{first}}"}""");
        branch.Answer(new ToolCallBlock("again", "artifact", read.RootElement.Clone()));
        branch.Answer(new TextBlock("Done."));
        CompileOptions options = Branches.Options(20_000) with { Budget = Branches.Budget(20_000) with { LowWater = 0 } };

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);

        Assert.True(((ResultItem)branch.Items[2]).Seq is var seq && result.Reductions.Any(entry => entry.Seq == seq));
        Assert.Equal(1, result.Stats.FetchedBack);
        Assert.True(result.Stats.OutsideView > 0);
        Assert.Equal(options.FixedTokens + result.Stats.TokensAfter + result.Stats.Correction, result.Stats.InView);
        // Reads back are counted since the prompt (context pass 2B): a new prompt starts the count again.
        Assert.Equal(0, ContextCompiler.Compile(branch.User("Next.").Items, NoLedger, options).Stats.FetchedBack);
    }

    [Fact]
    public void A_summary_is_asked_in_parts_of_whole_rounds_and_the_harness_puts_them_together_item_by_item()
    {
        using JsonDocument call = JsonDocument.Parse("""{"path":"a.txt"}""");
        ModelMessage[] input =
        [
            new UserMessage(new string('u', 300)),
            new AssistantMessage([new ToolCallBlock("c1", "read", call.RootElement.Clone())]),
            new ToolResultMessage("c1", new string('r', 600), IsError: false),
            new TailMessage("<harness-state>\n</harness-state>"),
            new AssistantMessage([new TextBlock(new string('a', 300))]),
            new UserMessage(new string('v', 300)),
        ];

        List<List<ModelMessage>> parts = SummaryInput.Parts(input, room: 250, static message => Projected.UnitsOf(message) / 3)!;
        Assert.Equal(3, parts.Count);
        Assert.Contains(parts, static part => part.OfType<AssistantMessage>().Any(static answer => answer.Blocks.OfType<ToolCallBlock>().Any()) && part.OfType<ToolResultMessage>().Any());
        Assert.Contains(parts, static part => part is [TailMessage, AssistantMessage, ..] or [.., TailMessage, AssistantMessage]);
        Assert.Null(SummaryInput.Parts(input, room: 100, static message => Projected.UnitsOf(message) / 3));
        Assert.Single(SummaryInput.Parts(input, room: 10_000, static message => Projected.UnitsOf(message) / 3)!);
        (List<ModelMessage> head, List<ModelMessage> tail) = SummaryInput.Split([.. input])!.Value;
        Assert.Equal(input.Length, head.Count + tail.Count);
        Assert.Null(SummaryInput.Split([input[0]]));

        JsonElement Part(string objective, string decision, string file) => CognitionJson.Build(writer =>
        {
            writer.WriteString("objective", objective);
            writer.WriteString("currentState", "state of " + objective);
            Array(writer, "nextSteps", ["next of " + objective]);
            Array(writer, "failedApproaches", []);
            Array(writer, "decisions", [decision, "shared"]);
            Array(writer, "openItems", []);
            Array(writer, "fileRefs", [file]);
            Array(writer, "evidenceRefs", []);
        });
        JsonElement combined = SummaryInput.Combine([Part("first", "one", "a.txt"), Part("second", "two", "b.txt")]);
        Assert.Equal("second", combined.GetProperty("objective").GetString());
        Assert.Equal(["next of second"], SummaryChecks.Strings(combined, "nextSteps").ToArray());
        Assert.Equal(["one", "shared", "two"], SummaryChecks.Strings(combined, "decisions").ToArray());
        Assert.Equal(["a.txt", "b.txt"], SummaryChecks.Strings(combined, "fileRefs").ToArray());
    }

    private static void Array(Utf8JsonWriter writer, string name, string[] items) => SummaryCheckpoint.Array(writer, name, items);

    private static Branches TwoTurns()
    {
        var branch = new Branches().User("First task.");
        for (int round = 0; round < 8; round++)
        {
            branch.Round("read", 6_000);
        }

        branch.Say("The first task is done.", thinking: Branches.Text(3_000, 't')).User("Second task.");
        for (int round = 0; round < 8; round++)
        {
            branch.Round("read", 6_000);
        }

        return branch.Say("Working on the second.", thinking: Branches.Text(500, 's'));
    }
}
