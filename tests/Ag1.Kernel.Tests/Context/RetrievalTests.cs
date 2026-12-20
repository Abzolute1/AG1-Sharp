using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Tests.Context.Properties;
using Ag1.Testing;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Retrieval in one call (context pass 2B; audit X2, X10): a shaped result names its artifact and the read that continues it; a read by
/// lines returns numbered lines, what part of what it is, and the next part, and is linked to its artifact as a page; a search ranks the
/// whole query before its words, more words before fewer, and gives each hit the read that shows it; a shaped form is recoverable byte
/// for byte from its artifact.
/// </summary>
public sealed class RetrievalTests
{
    private static readonly SequentialIdSource Ids = new(5_000);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_large_log_is_shaped_into_its_head_a_map_of_what_failed_and_its_tail_with_the_read_that_continues_it()
    {
        string log = string.Concat(Enumerable.Range(1, 600).Select(static line => line switch
        {
            321 => "error CS0103: The name 'Totl' does not exist in the current context\n",
            450 => "FAILED Ag1.Tests.Sums.Adds_two_numbers\n",
            _ => string.Create(CultureInfo.InvariantCulture, $"step {line}: compiling a file of the project\n"),
        }));
        var source = new StubSource("art_" + new string('a', 32), "shell", log, Encoding.UTF8.GetByteCount(log), new string('0', 64));

        string form = ShapedText.For(source);

        Assert.StartsWith(ShapedText.Header, form, StringComparison.Ordinal);
        Assert.Contains("size: " + source.Bytes.ToString(CultureInfo.InvariantCulture) + " bytes in 600 lines", form, StringComparison.Ordinal);
        Assert.Contains("1| step 1: compiling", form, StringComparison.Ordinal);
        Assert.Contains("321| error CS0103", form, StringComparison.Ordinal);
        Assert.Contains("450| FAILED Ag1.Tests.Sums.Adds_two_numbers", form, StringComparison.Ordinal);
        Assert.Contains("600| step 600", form, StringComparison.Ordinal);
        Assert.Contains("op read, id " + source.ArtifactId + " and lines \"", form, StringComparison.Ordinal);
        Assert.InRange(form.Length, 1, 5_500);
        Assert.True(ArrivalRule.Shapes("shell", source.Bytes) && !ArrivalRule.Shapes("artifact", source.Bytes) && !ArrivalRule.Shapes("read", 20_000));
    }

    [Theory]
    [InlineData(3, 3, false)]
    [InlineData(3, 1, true)]
    [InlineData(4, 2, false)]
    [InlineData(42, 41, true)]
    public async Task The_suggested_read_recovers_a_clipped_line_even_when_the_head_and_tail_cover_all_line_numbers(int count, int clipped, bool finalNewline)
    {
        // A long one-line payload below the shell exit code and byte count used to suggest line 4 of 3.
        string payload = new string('x', 9_000) + "END_OF_PAYLOAD";
        string log = string.Join("\n", Enumerable.Range(1, count).Select(index => index == clipped ? payload : "ok")) + (finalNewline ? "\n" : "");
        byte[] content = Encoding.UTF8.GetBytes(log);
        ArtifactRecorded artifact = Artifact(content);
        var source = new StubSource(artifact.ArtifactId.ToString(), "shell", log, content.Length, "00");
        string range = string.Create(CultureInfo.InvariantCulture, $"{clipped}-{clipped}");

        string form = ShapedText.For(source);
        using var stream = new MemoryStream(content);
        Assert.Equal(form, await ShapedStream.ForAsync(source with { Text = null }, stream, Ct));
        Assert.Contains("[line cut]", form, StringComparison.Ordinal);
        Assert.DoesNotContain("END_OF_PAYLOAD", form, StringComparison.Ordinal);
        Assert.Contains("and lines \"" + range + "\"", form, StringComparison.Ordinal);
        Assert.Contains("END_OF_PAYLOAD", ArtifactLines.Read(artifact, content, range).GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_shaped_result_with_all_lines_shown_never_suggests_a_line_beyond_its_end()
    {
        const string Log = "one\ntwo\nthree";
        var source = new StubSource("art_0123", "shell", Log, Log.Length, "00");
        Assert.Contains("and lines \"1-3\"", ShapedText.For(source), StringComparison.Ordinal);
    }

    [Fact]
    public void A_read_by_lines_is_numbered_says_what_part_of_what_it_is_and_names_the_next_part()
    {
        byte[] content = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 500).Select(static line => string.Create(CultureInfo.InvariantCulture, $"line {line} of the stored result\n"))));
        ArtifactRecorded artifact = Artifact(content);

        JsonElement part = ArtifactLines.Read(artifact, content, "41-120");
        JsonElement from = ArtifactLines.Read(artifact, content, "450");

        Assert.Equal(("41-120", 500, "121-320"), (part.GetProperty("lines").GetString(), part.GetProperty("totalLines").GetInt32(), part.GetProperty("nextLines").GetString()));
        string text = part.GetProperty("text").GetString()!;
        Assert.StartsWith("41| line 41 of the stored result\n", text, StringComparison.Ordinal);
        Assert.EndsWith("120| line 120 of the stored result\n", text, StringComparison.Ordinal);
        Assert.Equal(80, text.Count(static one => one == '\n'));
        Assert.Equal(("450-500", false), (from.GetProperty("lines").GetString(), from.TryGetProperty("nextLines", out _)));

        // The answer names the bytes it shows, so a part read back is linked to its artifact as a page is.
        string shown = Ag1.Tools.Catalog.ToolCatalog.CreateDefault().Render(new Ag1.Contracts.Tools.ToolReceipt("artifact", Domain.StateMachines.EffectCertainty.None, null, null, [], part), Sha256Digest.Compute("r"u8));
        Assert.True(ArtifactLinker.PageOf(shown, out ArtifactId linked, out PageRange? range));
        Assert.Equal(artifact.ArtifactId, linked);
        Assert.Equal(Encoding.UTF8.GetString(content, (int)range!.Offset, (int)range.Bytes), string.Concat(Enumerable.Range(41, 80).Select(static line => string.Create(CultureInfo.InvariantCulture, $"line {line} of the stored result\n"))));
        Assert.Contains("lines 41-120 of 500; next lines \"121-320\"", shown, StringComparison.Ordinal);

        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, Assert.Throws<ToolException>(() => ArtifactLines.Read(artifact, content, "501")).Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, Assert.Throws<ToolException>(() => ArtifactLines.Read(artifact, content, "9-3")).Code);
    }

    [Fact]
    public async Task A_search_ranks_the_whole_query_first_then_more_words_then_failures_and_gives_each_hit_its_read()
    {
        var blobs = new MemoryBlobs();
        byte[] older = Encoding.UTF8.GetBytes("the cache key was stale\nnothing here\nkey rotation failed with an error\n");
        byte[] newer = Encoding.UTF8.GetBytes("a key\nthe cache key\nno match\n");
        blobs.Put(older);
        blobs.Put(newer);
        ArtifactRecorded first = Artifact(older);
        ArtifactRecorded second = Artifact(newer);

        JsonElement found = await ArtifactSearch.RunAsync(blobs, [second, first], "cache key", 10, Ct);

        (string, int)[] hits = [.. found.GetProperty("hits").EnumerateArray().Select(static hit => (hit.GetProperty("artifact").GetString()!, hit.GetProperty("line").GetInt32()))];
        Assert.Equal(
            [(second.ArtifactId.ToString(), 2), (first.ArtifactId.ToString(), 1), (first.ArtifactId.ToString(), 3), (second.ArtifactId.ToString(), 1)],
            hits);
        Assert.Equal($$"""{"op":"read","id":"{{first.ArtifactId}}","lines":"1-8"}""", found.GetProperty("hits")[2].GetProperty("read").GetString());
        Assert.Equal(4, found.GetProperty("matched").GetInt32());
    }

    private static ArtifactRecorded Artifact(byte[] content) =>
        new(ArtifactId.New(Ids), ArtifactKind.Result, Sha256Digest.Compute(content), content.Length, "shell", OperationId.New(Ids));
}
