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
/// The tool host's internal <c>digest</c> (plan revision 36, K4): the current SHA-256 of each named workspace file,
/// null for a name with no file, read through the workspace handle as <c>read</c> reads; every hostile path is refused
/// as it is by every other tool, and nothing outside the workspace is ever hashed.
/// </summary>
public sealed class DigestTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static string Hex(byte[] content) => ExpectedDigest.Hex(Sha256Digest.Compute(content));

    private static string Quote(string text) => JsonSerializer.Serialize(text, StringJson.Default.String);

    [Fact]
    public async Task Each_named_file_is_hashed_whole_and_a_missing_one_is_null()
    {
        byte[] big = new byte[3 * 1024 * 1024 + 17];
        big.AsSpan().Fill(0xA5);
        _bench.Files.Write("notes.txt", "hello");
        _bench.Put("data.bin", big);
        _bench.Files.Write(Path.Combine("src", "a.cs"), "class A;");

        ToolRun run = await _bench.RunAsync("digest", """{"paths":["notes.txt","missing.txt","data.bin","src/a.cs"]}""", ContainmentTier.ReadOnly);

        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Equal(EffectCertainty.None, run.Receipt.Effect);
        Assert.Equal(
            new DigestData([
                new DigestedFile("notes.txt", Hex(Encoding.UTF8.GetBytes("hello"))),
                new DigestedFile("missing.txt", null),
                new DigestedFile("data.bin", Hex(big)),
                new DigestedFile("src/a.cs", Hex(Encoding.UTF8.GetBytes("class A;"))),
            ]),
            run.Data<DigestData>(),
            new DigestDataComparer());
    }

    [Theory]
    [InlineData(0, ToolStatus.Failed)]
    [InlineData(1, ToolStatus.Succeeded)]
    [InlineData(128, ToolStatus.Succeeded)]
    [InlineData(129, ToolStatus.Failed)]
    public async Task One_to_128_files_are_hashed_and_no_file_or_more_are_refused(int count, ToolStatus expected)
    {
        string paths = string.Join(",", Enumerable.Range(1, count).Select(static n => Quote(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"f{n}.txt"))));

        ToolRun run = await _bench.RunAsync("digest", $$"""{"paths":[{{paths}}]}""", ContainmentTier.ReadOnly);

        Assert.Equal(expected, run.Status);
        if (expected == ToolStatus.Failed)
        {
            Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, run.ErrorCode);
        }
        else
        {
            Assert.Equal(count, run.Data<DigestData>().Files.Count);
        }
    }

    [Fact]
    public async Task Every_hostile_path_is_refused_and_nothing_outside_the_workspace_is_hashed()
    {
        _bench.Files.Write("inside.txt", "inside");
        _bench.Files.Write("LongFileNameForAlias.txt", "aliased file");
        _bench.PutOutside("secret.txt", "OUTSIDE");
        _bench.Files.Junction("link", _bench.Files.Outside);
        _bench.Files.Junction(Path.Combine("nested", "link"), _bench.Files.Outside);
        string outside = Hex(Encoding.UTF8.GetBytes("OUTSIDE"));
        IReadOnlyList<(string Id, string Path, PathRefusal Refusal)> hostile = HostilePaths.Load();

        foreach ((string id, string path, PathRefusal refusal) in hostile)
        {
            ToolRun run = await _bench.RunAsync("digest", $$"""{"paths":[{{Quote(path)}}]}""", ContainmentTier.ReadOnly);
            string first = Path.Combine(_bench.Files.Root, path.Split('/')[0]);
            bool aliasAbsent = refusal == PathRefusal.Alias && !File.Exists(first) && !Directory.Exists(first);

            // Where the volume makes no 8.3 names a short name is an ordinary name, and one that names nothing is no file.
            Assert.True(aliasAbsent ? run.Status == ToolStatus.Succeeded : run.Status == ToolStatus.Failed, $"{id}: digest {run.Status}: {run.Text}");
            Assert.DoesNotContain(outside, run.Receipt.Data.GetRawText(), StringComparison.Ordinal);
            Assert.Equal(EffectCertainty.None, run.Receipt.Effect);
        }
    }

    /// <summary>Compares two results file by file.</summary>
    private sealed class DigestDataComparer : IEqualityComparer<DigestData>
    {
        public bool Equals(DigestData? x, DigestData? y) => x is not null && y is not null && x.Files.SequenceEqual(y.Files);

        public int GetHashCode(DigestData obj) => obj.Files.Count;
    }
}
