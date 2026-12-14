using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The tool host's internal <c>detect</c> (design spec P4.4 contract 8; plan revision 40, C1): the verifier markers
/// that are files at the workspace root, matched without case; the script names of the root <c>package.json</c>; and
/// the direct children of the root that hold <c>CMakeCache.txt</c>. Read through the workspace handle in the read-only
/// tier; it never fails for what a file holds.
/// </summary>
public sealed class DetectTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task The_markers_at_the_root_the_package_scripts_and_the_configured_cmake_directories_are_found()
    {
        foreach (string marker in new[] { "App.SLN", "App.slnx", "src.csproj", "package.json", "Cargo.toml", "go.mod", "pyproject.toml", "PyTest.INI", "setup.cfg", "CMakeLists.txt" })
        {
            _bench.Files.Write(marker, string.Empty);
        }

        _bench.Files.Write("package.json", """{"name":"app","scripts":{"build":"tsc","typecheck":"tsc --noEmit","test":"jest"}}""");
        _bench.Files.Write("README.md", "not a marker");
        _bench.Files.Write(Path.Combine("sub", "go.mod"), "below the root");
        _bench.Files.Write(Path.Combine("build", "CMakeCache.txt"), "configured");
        _bench.Files.Write(Path.Combine("out", "cmakecache.TXT"), "configured too");
        _bench.Files.Write(Path.Combine("docs", "index.md"), "no cache");
        _bench.Files.Write(Path.Combine("deep", "inner", "CMakeCache.txt"), "too deep");
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, "Cargo.toml.d"));
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, "Lib.csproj"));
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, "pytest.ini.d"));

        ToolRun run = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.None), (run.Status, run.Receipt.Effect));
        JsonElement data = run.Receipt.Data;
        Assert.Equal(
            ["App.SLN", "App.slnx", "Cargo.toml", "CMakeLists.txt", "go.mod", "package.json", "pyproject.toml", "PyTest.INI", "setup.cfg", "src.csproj"],
            Strings(data, "markers").Order(StringComparer.OrdinalIgnoreCase),
            StringComparer.Ordinal);
        Assert.Equal(["build", "typecheck", "test"], Strings(data, "scripts"), StringComparer.Ordinal);
        Assert.Equal(["build", "out"], Strings(data, "cmakeDirectories").Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_detection_reports_the_fingerprint_of_the_ignore_rules_a_goal_pins()
    {
        // Audit of 2026-12-02, G1: the rules in force travel with the verifiers, so that a goal can pin them.
        _bench.Files.Write("App.csproj", string.Empty);
        string? before = (await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly)).Receipt.Data.GetProperty("ignoreRules").GetString();
        _bench.Files.Write(Path.Combine(".ag1s", "ignore"), "src/\n");
        string? after = (await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly)).Receipt.Data.GetProperty("ignoreRules").GetString();

        Assert.Equal(64, before?.Length);
        Assert.Equal(64, after?.Length);
        Assert.NotEqual(before, after, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("""["scripts"]""")]
    [InlineData("""{"scripts":["build"]}""")]
    [InlineData("""{"name":"no scripts"}""")]
    public async Task A_package_json_that_holds_no_scripts_object_gives_no_scripts_and_is_still_a_marker(string package)
    {
        _bench.Files.Write("package.json", package);

        ToolRun run = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);

        Assert.Equal(ToolStatus.Succeeded, run.Status);
        Assert.Equal(["package.json"], Strings(run.Receipt.Data, "markers"), StringComparer.Ordinal);
        Assert.Empty(Strings(run.Receipt.Data, "scripts"));
    }

    [Fact]
    public async Task A_package_json_over_one_mebibyte_is_not_read_and_an_empty_workspace_has_nothing()
    {
        _bench.Files.Write("package.json", "{\"scripts\":{\"build\":\"x\"},\"pad\":\"" + new string('p', 1024 * 1024) + "\"}");

        ToolRun large = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);
        File.Delete(Path.Combine(_bench.Files.Root, "package.json"));
        ToolRun empty = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);

        Assert.Equal(["package.json"], Strings(large.Receipt.Data, "markers"), StringComparer.Ordinal);
        Assert.Empty(Strings(large.Receipt.Data, "scripts"));
        Assert.All(["markers", "scripts", "cmakeDirectories"], name => Assert.Empty(Strings(empty.Receipt.Data, name)));
    }

    [Fact]
    public async Task Verify_json_is_read_with_its_digest_and_text_and_what_cannot_be_read_says_why()
    {
        const string File = """{"verifiers":[]}""";
        ToolRun absent = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);
        _bench.Files.Write(Path.Combine(".ag1s", "verify.json"), File);
        ToolRun present = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);
        _bench.Put(Path.Combine(".ag1s", "verify.json"), [0x7B, 0xC3, 0x28, 0x7D]);
        ToolRun binary = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);
        _bench.Put(Path.Combine(".ag1s", "verify.json"), new byte[(64 * 1024) + 1]);
        ToolRun large = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);
        _bench.Put(Path.Combine(".ag1s", "verify.json"), new byte[64 * 1024]);
        ToolRun limit = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);
        System.IO.File.Delete(Path.Combine(_bench.Files.Root, ".ag1s", "verify.json"));
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, ".ag1s", "verify.json"));
        ToolRun directory = await _bench.RunAsync("detect", "{}", ContainmentTier.ReadOnly);

        Assert.All([absent, present, binary, large, limit, directory], static run => Assert.Equal(ToolStatus.Succeeded, run.Status));
        Assert.Equal(JsonValueKind.Null, absent.Receipt.Data.GetProperty("verifyFile").ValueKind);
        Assert.Equal(
            (16L, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(File))), File, JsonValueKind.Null),
            Verify(present));
        Assert.Equal((4L, Convert.ToHexStringLower(SHA256.HashData([0x7B, 0xC3, 0x28, 0x7D])), (string?)null, JsonValueKind.String), Verify(binary));
        Assert.Equal("it is not UTF-8 text", Problem(binary));
        Assert.Equal(((64L * 1024) + 1, (string?)null, (string?)null, JsonValueKind.String), Verify(large));
        Assert.Equal("it is larger than 65536 bytes", Problem(large));
        Assert.Equal(JsonValueKind.Null, limit.Receipt.Data.GetProperty("verifyFile").GetProperty("problem").ValueKind);
        Assert.StartsWith("it could not be read: ", Problem(directory), StringComparison.Ordinal);
    }

    private static (long, string?, string?, JsonValueKind) Verify(ToolRun run)
    {
        JsonElement file = run.Receipt.Data.GetProperty("verifyFile");
        return (file.GetProperty("bytes").GetInt64(), file.GetProperty("sha256").GetString(), file.GetProperty("text").GetString(), file.GetProperty("problem").ValueKind);
    }

    private static string Problem(ToolRun run) => run.Receipt.Data.GetProperty("verifyFile").GetProperty("problem").GetString()!;

    private static string[] Strings(JsonElement data, string name) => [.. data.GetProperty(name).EnumerateArray().Select(static item => item.GetString()!)];
}
