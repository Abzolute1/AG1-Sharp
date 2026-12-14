using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>
/// Design spec §7.12.2, §7.12.3 (R1, R2), AC-4.27: what the compile function does to a conversation written
/// out by hand — below pressure, under pressure, in the protected window, with leases, and when the
/// configuration key has changed.
/// </summary>
public sealed class CompilerTests
{
    private static readonly Dictionary<long, Rung> NoLedger = [];

    private static Branches Long(int rounds = 12, int resultBytes = 6_000)
    {
        var branch = new Branches().User("Find the bug.");
        for (int round = 0; round < rounds; round++)
        {
            branch.Round("read", resultBytes);
        }

        return branch.Say("Still looking.");
    }

    [Fact]
    public void Below_pressure_the_projection_is_the_conversation_as_it_was_written()
    {
        Branches branch = new Branches().User("Hello.").Round("read", 3_000).Round("write", 200, payloadBytes: 5_000).Say("Done.", thinking: "Let me think.");

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Branches.Options(200_000));

        Assert.Empty(result.Reductions);
        Assert.Equal(branch.Items.Count, result.Projection.Count);
        Assert.Same(((AssistantItem)branch.Items[1]).Message, result.Projection[1]);
        Assert.Contains("line 00000", ((ToolResultMessage)result.Projection[2]).Content, StringComparison.Ordinal);
        Assert.Equal((result.Stats.TokensBefore, 0, false, -1), (result.Stats.TokensAfter, result.Stats.OverTargetTokens, result.Stats.Rebase, result.Stats.FirstChangedIndex));
        Assert.Equal(124_000 - 200 - result.Stats.TokensAfter, result.Stats.Headroom);
    }

    [Fact]
    public void Under_pressure_results_outside_the_protected_window_become_stubs_newest_first_down_to_the_low_water_mark()
    {
        Branches branch = Long();
        CompileOptions options = Branches.Options(window: 20_000);

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);

        // The last three answers and what follows them are protected; of the rest, the newest results went first,
        // and no further back than the low-water mark needed.
        long[] reduced = [.. result.Reductions.Select(static entry => entry.Seq)];
        long[] results = [.. branch.Items.OfType<ResultItem>().Select(static item => item.Seq).Where(seq => seq < branch.Items[^5].Seq)];
        Assert.NotEmpty(reduced);
        Assert.All(result.Reductions, static entry => Assert.InRange(entry.Rung, Rung.ResultStub, Rung.MetadataEvicted));
        Assert.Equal(reduced.OrderDescending(), reduced);
        Assert.Equal(results.TakeLast(reduced.Length), reduced.Order());
        Assert.True(reduced.Length < results.Length, "every result was reduced although fewer were enough");
        Assert.True(options.FixedTokens + result.Stats.TokensAfter <= options.Budget.LowWater);
        Assert.True(result.Stats.ResidentStubTokens <= options.Budget.StubBudget);
    }

    [Fact]
    public void A_stub_stands_in_the_envelope_names_its_artifact_and_keeps_the_call_and_result_together()
    {
        Branches branch = Long();

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Branches.Options(window: 20_000));

        // A stub, not an evicted line: R4 takes the newest stubs first (audit 2026-12-02, X5), and this test once took the first reduction.
        var first = (ResultItem)branch.Items.First(item => item.Seq == result.Reductions.First(static entry => entry.Rung == Rung.ResultStub).Seq);
        ToolResultMessage stub = result.Projection.OfType<ToolResultMessage>().Single(message => string.Equals(message.ToolCallId, first.CallId, StringComparison.Ordinal));
        Assert.StartsWith("<untrusted source=\"stub:read\"", stub.Content, StringComparison.Ordinal);
        Assert.Contains(StubText.Header, stub.Content, StringComparison.Ordinal);
        Assert.Contains("artifact: " + first.Stored!.ArtifactId, stub.Content, StringComparison.Ordinal);
        Assert.EndsWith($"</untrusted boundary=\"{Branches.Boundary}\">", stub.Content, StringComparison.Ordinal);
        Assert.Equal(branch.Items.Count, result.Projection.Count);

        // The artifact holds the text the result was written with, and the result as written still carries it.
        Assert.Equal(first.Stored.Text, branch.Stored[first.Stored.ArtifactId]);
        Assert.Contains(first.Stored.Text!, first.Message.Content, StringComparison.Ordinal);
    }

    [Fact]
    public void Under_pressure_the_arguments_of_a_completed_write_become_a_reference_to_where_they_are_kept()
    {
        var branch = new Branches().User("Write the files.");
        for (int round = 0; round < 10; round++)
        {
            branch.Round("write", 200, payloadBytes: 8_000);
        }

        branch.Say("Written.");

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Branches.Options(window: 20_000));

        LedgerEntry entry = result.Reductions.First(static entry => entry.Rung == Rung.PayloadStub);
        var answer = (AssistantItem)branch.Items.First(item => item.Seq == entry.Seq);
        ToolCallBlock original = answer.Message.Blocks.OfType<ToolCallBlock>().Single();
        ToolCallBlock call = result.Projection.OfType<AssistantMessage>().SelectMany(static message => message.Blocks.OfType<ToolCallBlock>()).Single(block => string.Equals(block.Id, original.Id, StringComparison.Ordinal));
        PayloadRef payload = answer.Payloads[original.Id];
        Assert.Equal(
            (true, payload.Path, payload.ArtifactId, payload.Bytes, payload.Sha256, Projector.WorkingTreeNote),
            (call.Arguments.GetProperty("archivedToolPayload").GetBoolean(), call.Arguments.GetProperty("path").GetString(), call.Arguments.GetProperty("payloadArtifact").GetString(), call.Arguments.GetProperty("bytes").GetInt64(), call.Arguments.GetProperty("sha256").GetString(), call.Arguments.GetProperty("note").GetString()));
        Assert.Equal(original.Arguments.GetRawText(), branch.Stored[payload.ArtifactId]);
    }

    [Fact]
    public void A_result_above_its_tools_budget_is_stored_from_the_start_even_in_the_protected_window()
    {
        Branches branch = new Branches().User("Read the big file.").Round("read", 30_000).Round("read", 2_000);

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Branches.Options(200_000));

        LedgerEntry entry = Assert.Single(result.Reductions);
        Assert.Equal((branch.Items[2].Seq, Rung.ResultStub), (entry.Seq, entry.Rung));
        Assert.False(result.Stats.Rebase);
        Assert.True(result.Stats.ResidentStubTokens > 0);
    }

    [Fact]
    public void Below_pressure_a_message_that_was_already_sent_is_never_changed()
    {
        Branches branch = new Branches().User("Read the big file.").Round("read", 30_000);

        // The result was sent as it was (by a compiler with a larger budget for it, say). It stays as it was sent.
        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Branches.Options(200_000, admitted: branch.Items.Count));

        Assert.Empty(result.Reductions);
        Assert.Equal(branch.Items.Count, result.Stats.UnchangedPrefix);
    }

    [Fact]
    public void A_leased_result_and_its_call_stay_in_view_within_a_tenth_of_the_target()
    {
        var branch = new Branches().User("Find the bug.").Round("read", 1_200, leased: true).Round("read", 1_200, leased: true).Round("read", 9_000, leased: true);
        for (int round = 0; round < 12; round++)
        {
            branch.Round("read", 6_000);
        }

        branch.Say("Still looking.");

        // A low-water mark of nothing: every message that may be reduced is.
        CompileOptions options = Branches.Options(window: 20_000) with { Budget = Branches.Budget(20_000) with { LowWater = 0 } };

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);

        // The two small leased results fit a tenth of the target and stay, although they are the oldest; the
        // large one does not fit and is reduced like any other.
        long[] reduced = [.. result.Reductions.Select(static entry => entry.Seq)];
        Assert.DoesNotContain(branch.Items[2].Seq, reduced);
        Assert.DoesNotContain(branch.Items[4].Seq, reduced);
        Assert.Contains(branch.Items[6].Seq, reduced);
        Assert.Contains(branch.Items[8].Seq, reduced);
        Assert.InRange(result.Stats.LeasedTokens, 800, options.Budget.LeaseBudget);
    }

    [Fact]
    public void When_the_configuration_key_changed_every_eligible_message_is_reduced_whatever_the_pressure()
    {
        Branches branch = new Branches().User("One.")
            .Round("write", 200, payloadBytes: 5_000).Round("read", 3_000).Round("read", 3_000).Round("read", 3_000).Say("Done.")
            .User("Two.").Round("read", 3_000).Say("Done.");

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, Branches.Options(200_000, admitted: branch.Items.Count, canonical: true));

        // Protected: the last user message, the three answers before it, and everything after. Before that
        // stand the write round and the first read: the read's result and the write's arguments are reduced.
        Assert.Equal([(branch.Items[4].Seq, Rung.ResultStub), (branch.Items[1].Seq, Rung.PayloadStub)], result.Reductions.Select(static entry => (entry.Seq, entry.Rung)));
        Assert.Equal((true, 1, 1, 0), (result.Stats.Rebase, result.Stats.FirstChangedIndex, result.Stats.UnchangedPrefix, result.Stats.OverTargetTokens));
    }

    [Fact]
    public void A_call_without_its_result_is_left_as_it_is_and_a_result_without_a_stored_copy_is_never_stubbed()
    {
        var branch = new Branches().User("Go.");
        for (int round = 0; round < 12; round++)
        {
            branch.Round("read", 6_000);
        }

        branch.Round("write", 200, payloadBytes: 9_000, answered: false);
        List<BranchItem> items = [.. branch.Items];
        var unstored = (ResultItem)items[2] with { Stored = null };
        items[2] = unstored;

        CompileResult result = ContextCompiler.Compile(items, NoLedger, Branches.Options(window: 20_000));

        // A result kept nowhere else is never stubbed; it may leave the view only whole, in an archive that holds it as it was sent
        // (context pass 2B, X4).
        Assert.DoesNotContain(result.Reductions, entry => entry.Seq == unstored.Seq && entry.Rung < Rung.SegmentArchived);
        Assert.DoesNotContain(items[^1].Seq, result.Reductions.Select(static entry => entry.Seq));
        Assert.Same(((AssistantItem)items[^1]).Message, result.Projection[^1]);
    }

    [Fact]
    public void A_result_whose_stub_would_be_no_smaller_is_not_stubbed()
    {
        // Barely over the threshold, and every line of it would be kept as salient: the stub is longer than the text.
        string noisy = string.Concat(Enumerable.Range(0, 6).Select(static n => $"error {n}: " + new string('e', 165) + "\n"));
        var branch = new Branches().User("Go.");
        for (int round = 0; round < 14; round++)
        {
            branch.Round("read", 6_000);
        }

        List<BranchItem> items = [.. branch.Items];
        var small = (ResultItem)items[2];
        items[2] = Branches.Result(small.Seq, small.CallId, "ls", noisy, small.Stored! with { Tool = "ls", Text = noisy });

        CompileResult result = ContextCompiler.Compile(items, NoLedger, Branches.Options(window: 20_000) with { Budget = Branches.Budget(20_000) with { LowWater = 0 } });

        // It is never a stub: with a low-water mark of nothing its round is archived as it stands.
        Assert.True(noisy.Length >= ContextCompiler.ResultStubBytes);
        Assert.Equal(Rung.SegmentArchived, result.Reductions.Single(entry => entry.Seq == small.Seq).Rung);
        Assert.DoesNotContain(result.Projection.OfType<ToolResultMessage>(), static message => message.Content.Contains("artifact: art_r3", StringComparison.Ordinal));
    }

    [Fact]
    public void What_cannot_be_reduced_is_reported_as_over_target_and_never_cut()
    {
        Branches branch = new Branches().User(Branches.Text(60_000, 'u')).Say("That is a lot.");
        CompileOptions options = Branches.Options(window: 8_000);

        CompileResult result = ContextCompiler.Compile(branch.Items, NoLedger, options);

        Assert.Empty(result.Reductions);
        Assert.Equal(options.FixedTokens + result.Stats.TokensAfter - options.Budget.Target, result.Stats.OverTargetTokens);
        Assert.True(result.Stats.OverTargetTokens > 0);
        Assert.Equal(60_000, ((UserMessage)result.Projection[0]).Text.Length);
        Assert.Equal(0, result.Stats.Headroom);
    }

    [Fact]
    public void A_branch_that_is_too_long_or_out_of_order_is_refused()
    {
        var tooMany = Enumerable.Range(1, ContextBudget.MaxMessages + 1).Select(static seq => (BranchItem)new UserItem(seq, new UserMessage("x"))).ToList();
        BranchItem[] outOfOrder = [new UserItem(2, new UserMessage("two")), new UserItem(1, new UserMessage("one"))];

        Assert.Equal(ErrorCodes.ContextTooLarge, Assert.Throws<Ag1Exception>(() => ContextCompiler.Compile(tooMany, NoLedger, Branches.Options(200_000))).Code);
        Assert.Equal(ErrorCodes.ContextBranchInvalid, Assert.Throws<Ag1Exception>(() => ContextCompiler.Compile(outOfOrder, NoLedger, Branches.Options(200_000))).Code);
        Assert.Empty(ContextCompiler.Compile([], NoLedger, Branches.Options(200_000)).Projection);
    }
}
