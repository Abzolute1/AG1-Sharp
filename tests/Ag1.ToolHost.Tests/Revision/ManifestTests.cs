using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Revision;
using Ag1.ToolHost.Tests.Support;

namespace Ag1.ToolHost.Tests.Revision;

/// <summary>
/// The manifest of protected files (design spec P4.4 contract 9; plan revision 39, V5): every file not ignored that
/// matches a glob, with its digest, sorted as the revision sorts, under the same limits; a glob that is not one is
/// refused.
/// </summary>
public sealed class ManifestTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Hex(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    [Fact]
    public async Task The_manifest_holds_every_file_that_matches_a_protected_glob_with_its_digest()
    {
        foreach ((string path, string content) in new[]
        {
            ("src/App.csproj", "app"), ("tests/App.Tests/App.Tests.csproj", "tests"), ("tests/App.Tests/UnitTest1.cs", "t1"),
            ("web/package.json", "nested package"), ("package.json", "{}"), ("web/__tests__/a.js", "a"), ("web/src/b.test.ts", "b"),
            ("tests/App.Tests/bin/App.Tests.dll", "ignored: bin"), ("README.md", "no"),
        })
        {
            _bench.Files.Write(path.Replace('/', Path.DirectorySeparatorChar), content);
        }

        WorkspaceManifest manifest = await ManifestCalculator.ComputeAsync(
            _bench.Workspace, ["**/*Test*/**", "**/*Tests.csproj", "**/*.runsettings", "**/*.test.*", "**/__tests__/**", "package.json"], Ct);

        Assert.Equal(
            [
                new ManifestEntry("package.json", Hex("{}")),
                new ManifestEntry("tests/App.Tests/App.Tests.csproj", Hex("tests")),
                new ManifestEntry("tests/App.Tests/UnitTest1.cs", Hex("t1")),
                new ManifestEntry("web/__tests__/a.js", Hex("a")),
                new ManifestEntry("web/src/b.test.ts", Hex("b")),
            ],
            manifest.Files);
        Assert.Equal(2L + 5 + 2 + 1 + 1, manifest.Bytes);
    }

    [Fact]
    public async Task The_manifest_keeps_the_revision_s_limits()
    {
        _bench.Files.Write("a.test.js", "a");
        _bench.Files.Write("b.test.js", "b");

        ToolException refused = await Assert.ThrowsAsync<ToolException>(() => ManifestCalculator.ComputeAsync(_bench.Workspace, ["**/*.test.*"], new SourceLimits(1, 100), Ct));

        Assert.Equal(ErrorCodes.SourceTooLargeToCertify, refused.Code);
    }

    [Theory]
    [InlineData("**")]
    [InlineData("**/**")]
    [InlineData("a**b")]
    [InlineData("src//x")]
    [InlineData("/abs")]
    [InlineData("")]
    public async Task A_glob_that_is_not_one_is_refused(string glob)
    {
        ToolException refused = await Assert.ThrowsAsync<ToolException>(() => ManifestCalculator.ComputeAsync(_bench.Workspace, [glob], Ct));

        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, refused.Code);
    }

    [Fact]
    public async Task No_glob_or_more_than_64_are_refused()
    {
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, (await Assert.ThrowsAsync<ToolException>(() => ManifestCalculator.ComputeAsync(_bench.Workspace, [], Ct))).Code);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, (await Assert.ThrowsAsync<ToolException>(() => ManifestCalculator.ComputeAsync(_bench.Workspace, [.. Enumerable.Range(1, 65).Select(static n => $"f{n}.txt")], Ct))).Code);
        Assert.Empty((await ManifestCalculator.ComputeAsync(_bench.Workspace, [.. Enumerable.Range(1, 64).Select(static n => $"f{n}.txt")], Ct)).Files);
    }
}
