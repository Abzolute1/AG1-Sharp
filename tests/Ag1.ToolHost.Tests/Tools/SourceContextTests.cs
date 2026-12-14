using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The tool host's <c>source_context</c> (design spec P4.4 contract 7; plan revision 38, S5): at most 8 excerpts, each
/// with the file it came from and the lines it shows; current, missing or invalid; filled in order into 4,000 to
/// 24,000 characters, one that does not fit cut at a line; read through the workspace handle, every hostile path
/// refused, nothing outside the workspace ever read.
/// </summary>
public sealed class SourceContextTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static string Hex(string content) => ExpectedDigest.Hex(Sha256Digest.Compute(Encoding.UTF8.GetBytes(content)));

    private static string Quote(string text) => JsonSerializer.Serialize(text, StringJson.Default.String);

    private static string Lines(int count, string name) => string.Concat(Enumerable.Range(1, count).Select(n => string.Create(CultureInfo.InvariantCulture, $"{name} line {n}\n")));

    [Fact]
    public async Task Each_excerpt_shows_its_lines_and_names_its_file_as_read()
    {
        string a = Lines(10, "a");
        _bench.Files.Write("a.txt", a);
        _bench.Files.Write(Path.Combine("src", "b.cs"), "one\r\ntwo\r\nthree");

        ToolRun run = await _bench.RunAsync("source_context", """{"excerpts":[{"path":"a.txt","start":3,"end":4},{"path":"src/b.cs","start":2,"end":99},{"path":"a.txt","start":9,"end":99}]}""", ContainmentTier.ReadOnly);

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.None), (run.Status, run.Receipt.Effect));
        SourceContextData data = run.Data<SourceContextData>();
        Assert.Equal(
            [
                new Excerpt("a.txt", "current", "file:a.txt@sha256:" + Hex(a), "3-4", "a line 3\na line 4", Truncated: false),
                new Excerpt("src/b.cs", "current", "file:src/b.cs@sha256:" + Hex("one\r\ntwo\r\nthree"), "2-3", "two\nthree", Truncated: false),
                new Excerpt("a.txt", "current", "file:a.txt@sha256:" + Hex(a), "9-10", "a line 9\na line 10", Truncated: false),
            ],
            data.Excerpts);
        Assert.Equal("a line 3\na line 4".Length + "two\nthree".Length + "a line 9\na line 10".Length, data.Chars);
    }

    [Fact]
    public async Task A_missing_file_a_binary_one_a_large_one_and_a_range_past_the_end_are_said_so()
    {
        _bench.Files.Write("short.txt", "only\n");
        _bench.Put("image.bin", [0x41, 0, 0, 0x42]);
        _bench.Put("large.txt", Encoding.UTF8.GetBytes(new string('x', (8 * 1024 * 1024) + 1)));

        ToolRun run = await _bench.RunAsync(
            "source_context",
            """{"excerpts":[{"path":"gone.txt","start":1,"end":2},{"path":"image.bin","start":1,"end":1},{"path":"large.txt","start":1,"end":1},{"path":"short.txt","start":2,"end":3}]}""",
            ContainmentTier.ReadOnly);

        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Equal(
            [("gone.txt", "missing", false), ("image.bin", "invalid", true), ("large.txt", "invalid", false), ("short.txt", "invalid", true)],
            run.Data<SourceContextData>().Excerpts.Select(static excerpt => (excerpt.Path, excerpt.Status, excerpt.File is not null)));
        Assert.All(run.Data<SourceContextData>().Excerpts, static excerpt => Assert.Equal((null, string.Empty), (excerpt.Lines, excerpt.Text)));
    }

    [Fact]
    public async Task Excerpts_fill_the_capsule_in_order_and_one_that_does_not_fit_is_cut_at_a_line()
    {
        string big = Lines(400, "big");
        _bench.Files.Write("big.txt", big);
        _bench.Files.Write("small.txt", "small\n");

        // max_chars 10 is clamped to 4,000; the second excerpt then has no room.
        ToolRun run = await _bench.RunAsync("source_context", """{"excerpts":[{"path":"big.txt","start":1,"end":400},{"path":"small.txt","start":1,"end":1}],"maxChars":10}""", ContainmentTier.ReadOnly);

        Excerpt[] excerpts = [.. run.Data<SourceContextData>().Excerpts];
        Assert.True(excerpts[0].Truncated);
        Assert.InRange(excerpts[0].Text.Length, 3_900, 4_000);
        Assert.EndsWith("\n", big[..(excerpts[0].Text.Length + 1)], StringComparison.Ordinal);
        int shown = excerpts[0].Text.Split('\n').Length;
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"1-{shown}"), excerpts[0].Lines);
        Assert.Equal(("current", true, string.Empty, (string?)null), (excerpts[1].Status, excerpts[1].Truncated, excerpts[1].Text, excerpts[1].Lines));
        Assert.Equal(excerpts[0].Text.Length, run.Data<SourceContextData>().Chars);

        // At most 24,000: a larger size is clamped to it; 12,000 when none is given.
        _bench.Files.Write("huge.txt", Lines(3_000, "huge"));
        ToolRun wide = await _bench.RunAsync("source_context", """{"excerpts":[{"path":"huge.txt","start":1,"end":3000}],"maxChars":1000000}""", ContainmentTier.ReadOnly);
        Assert.InRange(wide.Data<SourceContextData>().Chars, 23_900, 24_000);
        ToolRun usual = await _bench.RunAsync("source_context", """{"excerpts":[{"path":"huge.txt","start":1,"end":3000}]}""", ContainmentTier.ReadOnly);
        Assert.InRange(usual.Data<SourceContextData>().Chars, 11_900, 12_000);
        ToolRun whole = await _bench.RunAsync("source_context", """{"excerpts":[{"path":"big.txt","start":1,"end":400}],"maxChars":24000}""", ContainmentTier.ReadOnly);
        Assert.Equal((false, big.TrimEnd('\n')), (whole.Data<SourceContextData>().Excerpts[0].Truncated, whole.Data<SourceContextData>().Excerpts[0].Text));
    }

    [Theory]
    [InlineData("""{"excerpts":[]}""")]
    [InlineData("""{"excerpts":[{"path":"a","start":1,"end":1},{"path":"a","start":1,"end":1},{"path":"a","start":1,"end":1},{"path":"a","start":1,"end":1},{"path":"a","start":1,"end":1},{"path":"a","start":1,"end":1},{"path":"a","start":1,"end":1},{"path":"a","start":1,"end":1},{"path":"a","start":1,"end":1}]}""")]
    [InlineData("""{"excerpts":[{"path":"a","start":3,"end":2}]}""")]
    [InlineData("""{"excerpts":[{"path":"a","start":0,"end":2}]}""")]
    public async Task No_excerpt_more_than_eight_or_a_backward_range_are_refused(string arguments)
    {
        ToolRun run = await _bench.RunAsync("source_context", arguments, ContainmentTier.ReadOnly);

        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (run.Status, run.ErrorCode));
    }

    [Fact]
    public async Task Every_hostile_path_is_refused_and_nothing_outside_the_workspace_is_read()
    {
        _bench.Files.Write("inside.txt", "inside");
        _bench.Files.Write("LongFileNameForAlias.txt", "aliased file");
        _bench.PutOutside("secret.txt", "OUTSIDE");
        _bench.Files.Junction("link", _bench.Files.Outside);
        _bench.Files.Junction(Path.Combine("nested", "link"), _bench.Files.Outside);
        foreach ((string id, string path, PathRefusal refusal) in HostilePaths.Load())
        {
            ToolRun run = await _bench.RunAsync("source_context", $$"""{"excerpts":[{"path":{{Quote(path)}},"start":1,"end":1}]}""", ContainmentTier.ReadOnly);
            string first = Path.Combine(_bench.Files.Root, path.Split('/')[0]);
            bool aliasAbsent = refusal == PathRefusal.Alias && !File.Exists(first) && !Directory.Exists(first);

            // Where the volume makes no 8.3 names a short name is an ordinary name, and one that names nothing is missing.
            Assert.True(aliasAbsent ? run.Status == ToolStatus.Succeeded : run.Status == ToolStatus.Failed, $"{id}: source_context {run.Status}: {run.Text}");
            Assert.DoesNotContain("OUTSIDE", run.Receipt.Data.GetRawText(), StringComparison.Ordinal);
            Assert.Equal(EffectCertainty.None, run.Receipt.Effect);
        }
    }
}
