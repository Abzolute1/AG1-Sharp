using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>A small window with several reads or artifact searches in a single answer.</summary>
public sealed class SmallWindowTests
{
    private const string Hash = "123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0";

    [Fact]
    public void A_read_exposes_the_first_lines_instead_of_repeating_the_source_metadata()
    {
        const string path = "notes/one å.txt";
        const string header = $"path: {path}\nsha256: {Hash}\n";
        const string warning = "encoding: utf-16; write and edit keep it";
        string raw = $"{header}{warning}\nlines 1-45 of 56; more follow, continue with offset 46\n1 First line\n2 The release name is OPAL-6.\n{Branches.Text(2000)}";
        var file = new StubSource("art_file", "read", raw, raw.Length, Hash, $"file:{path}@sha256:{Hash}", "1-45");
        string text = StubText.For(file);
        Assert.Contains($"source: {file.FileReference} lines 1-45", text, StringComparison.Ordinal);
        Assert.Contains("preview: " + warning, text, StringComparison.Ordinal);
        Assert.Contains("offset 46", text, StringComparison.Ordinal);
        Assert.Contains("OPAL-6", text, StringComparison.Ordinal);
        Assert.Equal(text, StubText.Read(file with { Text = null }, raw));
        Assert.Contains("preview: path:", StubText.For(file with { FileReference = null }), StringComparison.Ordinal);
        Assert.Contains("preview: path:", StubText.For(file with { FileReference = $"file:two@sha256:{Hash}" }), StringComparison.Ordinal);
        string changed = raw.Replace(Hash, new string('f', 64), StringComparison.Ordinal);
        Assert.Contains("preview: path:", StubText.Read(file, changed), StringComparison.Ordinal);
        Assert.Contains("preview: path:", StubText.Read(file, header.TrimEnd()), StringComparison.Ordinal);
    }

    [Fact]
    public void A_small_result_can_skip_an_expensive_preview_only_on_the_last_resort_pass()
    {
        var one = new Branches().User("Look up a file.").Round("read", 840);
        CompileOptions fit = Branches.Options(16_384) with { ArrivalLine = 1 };
        Assert.Empty(ContextCompiler.Compile(one.Items, new Dictionary<long, Rung>(), fit).Reductions);
        CompileResult compact = ContextCompiler.Compile(one.Items, new Dictionary<long, Rung>(), fit with { SetAsideAll = true });
        Assert.Equal(Rung.MetadataEvicted, Assert.Single(compact.Reductions).Rung);
        Assert.True(compact.Stats.TokensAfter < compact.Stats.TokensBefore);
        string stored = Assert.Single(one.Stored.Keys);
        Assert.Contains($"artifact: {stored}\n", Assert.Single(compact.Projection.OfType<ToolResultMessage>()).Content, StringComparison.Ordinal);

        var tiny = new Branches().User("One more.").Round("read", 5);
        Assert.Empty(ContextCompiler.Compile(tiny.Items, new Dictionary<long, Rung>(), fit with { SetAsideAll = true }).Reductions);
    }

    [Fact]
    public void A_previous_builds_recorded_marker_is_kept_byte_for_byte()
    {
        var branch = new Branches().User("Continue.").Round("read", 3500);
        var item = (ResultItem)branch.Items[^1];
        string old = $"[stored result evicted: 1 artifact, 3500 bytes. {Projector.SearchHint}]\nartifact: {item.Stored!.ArtifactId}\n";
        ToolResultMessage message = Projector.WrapResult(item, old, Branches.Boundary);
        var forms = new FormStore();
        Projected recorded = forms.Add(item.Seq, Rung.MetadataEvicted, Projected.Written(message));
        var ledger = new Dictionary<long, Rung> { [item.Seq] = Rung.MetadataEvicted };
        CompileResult result = ContextCompiler.Compile(branch.Items, ledger, Branches.Options(16_384) with { Store = forms });
        ToolResultMessage reused = Assert.Single(result.Projection.OfType<ToolResultMessage>());
        Assert.Same(recorded.Message, reused);
        Assert.Equal(ModelCodec.EncodeMessage(message), ModelCodec.EncodeMessage(reused));
    }

    [Fact]
    public void Seven_reads_and_fourteen_parallel_searches_keep_all_their_handles_in_16K()
    {
        // The live regression had a summary, a user prompt and these two protected batches.
        // Reserve room for all of that retained state before allocating space to the results.
        const int room = 16_384 - 4_096 - 512;
        var branch = new List<BranchItem> { new UserItem(1, new UserMessage("Read every file and keep the total.")) };
        AddBatch(branch, "read", 7, 20_000);
        AddBatch(branch, "artifact", 14, 3_550);
        CompileOptions options = Branches.Options(16_384, fixedTokens: 9_280) with { SetAsideAll = true, ArrivalLine = room };
        CompileResult result = ContextCompiler.Compile(branch, new Dictionary<long, Rung>(), options);
        Assert.True(result.Stats.InView <= room, $"The request took {result.Stats.InView} tokens with room for {room}.");
        Assert.Equal(21, result.Projection.OfType<ToolResultMessage>().Count());
        foreach (ResultItem original in branch.OfType<ResultItem>())
        {
            ToolResultMessage projected = Assert.Single(result.Projection.OfType<ToolResultMessage>(), m => string.Equals(m.ToolCallId, original.CallId, StringComparison.Ordinal));
            Assert.Contains($"artifact: {original.Stored!.ArtifactId}\n", projected.Content, StringComparison.Ordinal);
            Assert.StartsWith("<untrusted ", projected.Content, StringComparison.Ordinal);
        }
    }

    private static void AddBatch(List<BranchItem> branch, string tool, int count, int bytes)
    {
        using JsonDocument arguments = JsonDocument.Parse("{}");
        ToolCallBlock[] calls = [.. Enumerable.Range(1, count).Select(index => new ToolCallBlock(tool + index, tool, arguments.RootElement.Clone()))];
        branch.Add(new AssistantItem(branch.Count + 1, new AssistantMessage(calls)));
        foreach (ToolCallBlock call in calls)
        {
            string content = Branches.Text(bytes);
            var stored = new StubSource($"art_{branch.Count:x32}", tool, content, bytes, Hash);
            branch.Add(Branches.Result(branch.Count + 1, call.Id, tool, content, stored));
        }
    }
}
