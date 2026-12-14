using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing;

namespace Ag1.Security.Windows.Tests.Paths;

/// <summary>
/// Design spec AC-2.08: every path of <c>fixtures/paths/hostile.json</c> is refused with its stated reason by
/// every operation, and nothing outside the root is read, listed, created or changed.
/// </summary>
public sealed class RefusalTests : IDisposable
{
    private static readonly List<HostilePath> Fixture = Load();

    private readonly TestWorkspace _workspace = new();

    public RefusalTests()
    {
        _workspace.Write("inside.txt", "inside");
        _workspace.Write("LongFileNameForAlias.txt", "aliased file");
        _workspace.Write(Path.Combine("LongDirectoryName", "inner.txt"), "aliased directory");
        File.WriteAllText(Path.Combine(_workspace.Outside, "secret.txt"), "OUTSIDE");
        _workspace.Junction("link", _workspace.Outside);
        _workspace.Junction(Path.Combine("nested", "link"), _workspace.Outside);
    }

    public static TheoryData<string> Ids => [.. Fixture.Select(static entry => entry.Id)];

    [Fact]
    public void The_fixture_has_fifty_paths_covering_every_family_of_the_plan()
    {
        string[] families = [.. Fixture.Select(static entry => entry.Id[..entry.Id.LastIndexOf('-')]).Distinct(StringComparer.Ordinal)];

        Assert.Equal(50, Fixture.Count);
        Assert.Equal(50, Fixture.Select(static entry => entry.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(50, Fixture.Select(static entry => entry.Path).Distinct(StringComparer.Ordinal).Count());
        foreach (string family in (string[])["absolute", "drive-relative", "unc", "device", "dot", "stream", "device-name", "trailing", "alias", "long", "control"])
        {
            Assert.Contains(family, families, StringComparer.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void A_hostile_path_is_refused_by_every_operation_with_its_stated_reason(string id)
    {
        HostilePath entry = Fixture.Single(candidate => string.Equals(candidate.Id, id, StringComparison.Ordinal));
        string[] outsideBefore = TestWorkspace.NamesIn(_workspace.Outside);
        using WorkspaceHandle workspace = _workspace.Open();
        Action[] reads = [() => workspace.ReadAllBytes(entry.Path), () => workspace.List(entry.Path)];
        Action[] writes =
        [
            () => workspace.CreateDirectory(entry.Path),
            () => workspace.WriteAtomic(entry.Path, "planted"u8.ToArray(), expected: null),
            () => workspace.WriteAtomic(entry.Path, "planted"u8.ToArray(), Sha256Digest.Compute("OUTSIDE"u8)),
            () => workspace.RemoveExpected(entry.Path, Sha256Digest.Compute("OUTSIDE"u8)),
        ];

        // Where the volume makes no 8.3 names, a short name is no alias: reading it finds nothing, and writing
        // it would create an ordinary file of that name, so only the reads are asserted.
        bool aliasAbsent = entry.Refusal == PathRefusal.Alias && !ShortNameExists(entry);
        foreach (Action operation in aliasAbsent ? reads : [.. reads, .. writes])
        {
            WorkspacePathException error = Assert.Throws<WorkspacePathException>(operation);
            PathRefusal expected = aliasAbsent ? PathRefusal.None : entry.Refusal;
            Assert.True(expected == error.Refusal, $"{entry.Id}: expected {expected} but got {error.Refusal} ({error.Code}: {error.Message})");
        }

        Assert.Equal(outsideBefore, TestWorkspace.NamesIn(_workspace.Outside));
        Assert.Equal("OUTSIDE", File.ReadAllText(Path.Combine(_workspace.Outside, "secret.txt")));
        Assert.Equal("inside", Encoding.UTF8.GetString(workspace.ReadAllBytes("inside.txt")));
    }

    [Fact]
    public void A_lexical_refusal_is_decided_by_the_pure_rules_without_any_system_call()
    {
        HostilePath[] lexical = [.. Fixture.Where(static candidate => string.Equals(candidate.Stage, "lexical", StringComparison.Ordinal))];

        Assert.Equal(46, lexical.Length);
        foreach (HostilePath entry in lexical)
        {
            Assert.False(WorkspacePath.TryParse(entry.Path, out _, out PathRefusal refusal), entry.Id);
            Assert.Equal(entry.Refusal, refusal);
        }
    }

    public void Dispose() => _workspace.Dispose();

    /// <summary>Whether the volume gave the long-named file or directory of an alias entry an 8.3 short name.</summary>
    private bool ShortNameExists(HostilePath entry)
    {
        string first = Path.Combine(_workspace.Root, entry.Path.Split('/')[0]);
        return File.Exists(first) || Directory.Exists(first);
    }

    private static List<HostilePath> Load()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(RepositoryPaths.Root, "fixtures", "paths", "hostile.json")));
        var paths = new List<HostilePath>();
        foreach (JsonElement element in document.RootElement.GetProperty("paths").EnumerateArray())
        {
            string path = element.TryGetProperty("generate", out JsonElement generate)
                ? Generate(generate.GetString()!)
                : element.GetProperty("path").GetString()!;
            paths.Add(new HostilePath(
                element.GetProperty("id").GetString()!,
                element.GetProperty("stage").GetString()!,
                path,
                Enum.Parse<PathRefusal>(element.GetProperty("refusal").GetString()!)));
        }

        return paths;
    }

    private static string Generate(string specification)
    {
        string[] parts = specification.Split(':');
        int count = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
        return parts[0] switch
        {
            "component" => new string('a', count),
            "length" => new string('a', count),
            _ => string.Join('/', Enumerable.Repeat("a", count)),
        };
    }

    private sealed record HostilePath(string Id, string Stage, string Path, PathRefusal Refusal);
}
