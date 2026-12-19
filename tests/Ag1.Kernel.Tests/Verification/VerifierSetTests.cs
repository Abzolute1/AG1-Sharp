using System.Text;
using System.Text.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Verification;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Verification;

/// <summary>
/// The verifier catalog and its resolution (design spec P4.4 contract 8; plan revision 40, C1 and C2, R1 and R2):
/// every profile whose marker is present is active; Node's build is its typecheck or build script or none; CMake uses
/// the first configured build directory by the UTF-8 bytes of its name and is inactive without one; a verifier whose
/// program is pinned in no granted toolchain is unavailable; the definition and config digests are as stated.
/// </summary>
public sealed class VerifierSetTests
{
    private static readonly string[] Programs = ["dotnet.exe", "npm.cmd", "cargo.exe", "go.exe", "python.exe", "cmake.exe", "ctest.exe"];

    [Fact]
    public void Each_profile_is_active_when_its_marker_is_present_and_every_one_present_is_active()
    {
        VerifierSet all = Resolve(["App.slnx", "package.json", "Cargo.toml", "go.mod", "setup.cfg", "CMakeLists.txt"], ["build"], ["out"]);

        Assert.Equal(
            ["dotnet build", "dotnet test", "node build", "node test", "rust build", "rust test", "go build", "go test", "python test", "cmake build", "cmake test"],
            all.Definitions.Select(static definition => definition.Id + " " + definition.Kind),
            StringComparer.Ordinal);
        Assert.Empty(all.Unavailable);
        Assert.All(all.Definitions, static definition => Assert.Equal(ToolOutputChunk.MaxCommandBytes, definition.OutputLimitBytes));
        Assert.Equal(["build", "--nologo", "-v", "q", "-m:1", "-p:Ag1RunTestApplications=true"], Single(all, "dotnet", "test").Arguments);
        Assert.Equal(["-m", "pytest", "-q"], Single(all, "python", "test").Arguments);
        Assert.Equal(["test", "./..."], Single(all, "go", "test").Arguments);

        // Each marker alone, matched without case; a file that is no marker activates nothing.
        Assert.Equal(["dotnet"], Ids(Resolve(["src.CSPROJ"])));
        Assert.Equal(["dotnet"], Ids(Resolve(["a.sln"])));
        Assert.Equal(["python"], Ids(Resolve(["pytest.ini"])));
        Assert.Equal(["python"], Ids(Resolve(["PYPROJECT.toml"])));
        Assert.Empty(Resolve(["README.md", "Makefile"]).Definitions);
        Assert.Empty(VerifierSet.Resolve(default, Environment(Programs)).Definitions);
    }

    [Fact]
    public void Node_builds_with_its_typecheck_script_else_its_build_script_else_not_at_all()
    {
        Assert.Equal(["run", "typecheck", "--silent"], Single(Resolve(["package.json"], ["build", "typecheck", "lint"]), "node", "build").Arguments);
        Assert.Equal(["run", "build", "--silent"], Single(Resolve(["package.json"], ["lint", "build"]), "node", "build").Arguments);

        VerifierSet none = Resolve(["package.json"], ["lint"]);
        Assert.Equal(["node test"], none.Definitions.Select(static definition => definition.Id + " " + definition.Kind), StringComparer.Ordinal);
        Assert.Equal(["test", "--silent"], Single(none, "node", "test").Arguments);
    }

    [Fact]
    public void Cmake_uses_the_first_configured_directory_by_its_utf8_bytes_and_is_inactive_without_one()
    {
        // "Z" (0x5A) sorts before "b" (0x62) and "é" (0xC3 0xA9) after both.
        VerifierSet set = Resolve(["CMakeLists.txt"], [], ["é", "build", "Zout"]);
        Assert.Equal(["--build", "Zout"], Single(set, "cmake", "build").Arguments);
        Assert.Equal(["--test-dir", "Zout"], Single(set, "cmake", "test").Arguments);
        Assert.Equal("ctest.exe", Single(set, "cmake", "test").Program);

        // U+FF41 is EF BD 81 in UTF-8 and U+1F600 is F0 9F 98 80, but in UTF-16 the surrogate D83D sorts first.
        Assert.Equal(["--build", "\uFF41"], Single(Resolve(["CMakeLists.txt"], [], ["\U0001F600", "\uFF41"]), "cmake", "build").Arguments);

        Assert.Empty(Resolve(["CMakeLists.txt"]).Definitions);
        Assert.Empty(Resolve(["CMakeLists.txt"]).Unavailable);
    }

    [Fact]
    public void A_verifier_whose_program_is_in_no_granted_toolchain_is_unavailable_and_names_the_program()
    {
        VerifierSet set = VerifierSet.Resolve(Detected(["App.csproj", "package.json", "CMakeLists.txt"], ["build"], ["out"]), Environment(["dotnet.exe", "cmake.exe"]));

        Assert.Equal(["dotnet"], Ids(set));
        Assert.Equal([("node", "npm.cmd"), ("cmake", "ctest.exe")], set.Unavailable);

        Assert.Null(set.Find("node", "test", out ToolException? unavailable));
        Assert.Equal(ErrorCodes.VerifierUnavailable, unavailable!.Code);
        Assert.Equal("The verifier node is unavailable: npm.cmd is in no toolchain granted to this workspace. The owner can grant its toolchain.", unavailable.Message);
        // CMake lacks ctest.exe, so it has no build either: one verifier builds.
        Assert.Equal(("dotnet", "build"), Pair(set.Find(null, "build", out ToolException? one)));
        Assert.Null(one);
    }

    [Fact]
    public void A_check_names_one_active_verifier_or_is_refused_with_the_ones_there_are()
    {
        VerifierSet set = Resolve(["App.csproj", "go.mod", "pytest.ini"]);

        Assert.Equal(("go", "test"), Pair(set.Find("go", "test", out ToolException? none)));
        Assert.Null(none);
        Assert.Equal(("python", "test"), Pair(set.Find("python", "test", out _)));

        Assert.Null(set.Find(null, "test", out ToolException? several));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, several!.Code);
        Assert.Equal("Several active verifiers have a test command; name one of: dotnet, go, python.", several.Message);

        Assert.Null(set.Find("python", "build", out ToolException? noBuild));
        Assert.Equal("The workspace has no active verifier python with a build command; the active ones are: dotnet, go, python.", noBuild!.Message);
        Assert.Null(set.Find("rust", "test", out ToolException? inactive));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, inactive!.Code);
        Assert.Null(set.Find(null, "build", out ToolException? twoBuilds));
        Assert.Equal("Several active verifiers have a build command; name one of: dotnet, go.", twoBuilds!.Message);

        VerifierSet empty = VerifierSet.Resolve(Detected(["package.json"]), Environment([]));
        Assert.Null(empty.Find(null, "test", out ToolException? nothing));
        Assert.Equal("The workspace has no active verifier with a test command; the active ones are: none; unavailable, their program in no granted toolchain: node (npm.cmd).", nothing!.Message);
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, nothing.Code);
    }

    [Fact]
    public void The_definition_digest_and_the_config_digest_are_computed_as_contract_8_states_them()
    {
        VerifierSet set = VerifierSet.Resolve(Detected(["go.mod"]), Environment(["go.exe"]));
        VerifierDefinition test = Single(set, "go", "test");
        InterpreterIdentity pinned = Pin("go.exe");

        string json = "{\"arguments\":[\"test\",\"./...\"],\"kind\":\"test\",\"outputLimitBytes\":8388608,\"profile\":\"go\",\"program\":\"go.exe\","
            + "\"protectedGlobs\":[\"**/*_test.go\",\"**/testdata/**\",\"go.work\"],\"resolvedPath\":\"C:/toolchains/go.exe\",\"sha256\":\"" + Convert.ToHexStringLower(pinned.Sha256.ToArray()) + "\",\"timeoutMs\":300000}";
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes(json)), test.Digest);
        Assert.Equal(pinned, test.Pinned);

        // The sorted definition digests, one per line, then the digest of the empty string for the missing .ag1s/verify.json.
        string[] sorted = [.. set.Definitions.Select(static definition => definition.Digest.ToString()).Order(StringComparer.Ordinal)];
        string lines = string.Concat(sorted.Select(static digest => digest + "\n")) + Sha256Digest.Compute([]) + "\n";
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes(lines)), set.ConfigDigest());
        Sha256Digest user = Sha256Digest.Compute("{}"u8);
        Assert.Equal(Sha256Digest.Compute(Encoding.UTF8.GetBytes(string.Concat(sorted.Select(static digest => digest + "\n")) + user + "\n")), set.ConfigDigest(user));

        // Anything that runs differently is another definition: another pinned file, another argument.
        VerifierSet repinned = VerifierSet.Resolve(Detected(["go.mod"]), new ToolHostEnvironment([ContainmentTier.Write], [Pin("go.exe") with { Sha256 = Sha256Digest.Compute("other"u8) }]));
        Assert.NotEqual(test.Digest, Single(repinned, "go", "test").Digest);
        Assert.NotEqual(set.ConfigDigest(), repinned.ConfigDigest());
        Assert.NotEqual(test.Digest, (test with { Arguments = ["test", "./a"] }).Digest);
        Assert.NotEqual(test.Digest, (test with { WorkingDirectory = "src" }).Digest);
        Assert.NotEqual(test.Digest, (test with { OutputLimitBytes = 64L * 1024 * 1024 }).Digest);
    }

    [Fact]
    public void A_test_definition_whose_profile_reads_results_pins_its_format_in_its_digest_and_a_build_does_not()
    {
        // Plan revision 60, B3: the rules a receipt's results were read by are part of what a goal pins.
        VerifierSet set = VerifierSet.Resolve(Detected(["App.csproj"]), Environment(["dotnet.exe"]));
        VerifierDefinition test = Single(set, "dotnet", "test");
        VerifierDefinition build = Single(set, "dotnet", "build");
        ResultsFormat format = test.Profile!.Results!;
        InterpreterIdentity pinned = Pin("dotnet.exe");

        string json = "{\"arguments\":[\"build\",\"--nologo\",\"-v\",\"q\",\"-m:1\",\"-p:Ag1RunTestApplications=true\"],\"kind\":\"test\",\"outputLimitBytes\":8388608,\"profile\":\"dotnet\",\"program\":\"dotnet.exe\","
            + "\"protectedGlobs\":[\"**/*Test*/**\",\"**/*Tests.csproj\",\"**/*.runsettings\",\"**/*.sln\",\"**/*.slnx\",\"**/*.slnf\",\"**/Directory.Build.props\",\"**/Directory.Build.targets\",\"**/Directory.Build.rsp\",\"**/testconfig.json\",\"**/xunit.runner.json\",\"global.json\"],\"resolvedPath\":\"C:/toolchains/dotnet.exe\","
            + "\"results\":{\"failed\":" + JsonText(format.Failed) + ",\"failedTest\":" + JsonText(format.FailedTest)
            + ",\"skipped\":" + JsonText(format.Skipped) + ",\"total\":" + JsonText(format.Total) + "},"
            + "\"sha256\":\"" + Convert.ToHexStringLower(pinned.Sha256.ToArray()) + "\",\"timeoutMs\":300000}";
        Assert.Equal(Sha256Digest.Compute(Domain.Canonical.CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(json))), test.Digest);
        Assert.Same(format, test.CertifiedFormat);
        Assert.Null(build.CertifiedFormat);
        Assert.NotEqual(test.Digest, (test with { Profile = test.Profile with { Results = format with { Failed = "^failed: (?<count>\\d+)$" } } }).Digest);
        Assert.Null((test with { FromFile = true }).CertifiedFormat);
    }

    /// <summary>A string as a JSON string literal, escaped as the canonical form escapes it.</summary>
    private static string JsonText(string value)
    {
        using var buffer = new MemoryStream();
        using (var writer = new System.Text.Json.Utf8JsonWriter(buffer))
        {
            writer.WriteStringValue(value);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static (string, string)? Pair(VerifierDefinition? definition) => definition is null ? null : (definition.Id, definition.Kind);

    private static string[] Ids(VerifierSet set) => [.. set.Definitions.Select(static definition => definition.Id).Distinct(StringComparer.Ordinal)];

    private static VerifierDefinition Single(VerifierSet set, string id, string kind) =>
        Assert.Single(set.Definitions, definition => string.Equals(definition.Id, id, StringComparison.Ordinal) && string.Equals(definition.Kind, kind, StringComparison.Ordinal));

    private static VerifierSet Resolve(string[] markers, string[]? scripts = null, string[]? cmake = null) =>
        VerifierSet.Resolve(Detected(markers, scripts, cmake), Environment(Programs));

    private static JsonElement Detected(string[] markers, string[]? scripts = null, string[]? cmake = null)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach ((string name, string[] values) in new[] { ("markers", markers), ("scripts", scripts ?? []), ("cmakeDirectories", cmake ?? []) })
            {
                writer.WriteStartArray(name);
                foreach (string value in values)
                {
                    writer.WriteStringValue(value);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }

    private static InterpreterIdentity Pin(string program) => ScriptedToolHost.Pinned(VerifierSet.ProgramPrefix + program, "C:/toolchains/" + program);

    private static ToolHostEnvironment Environment(string[] programs) =>
        new([ContainmentTier.ReadOnly, ContainmentTier.Write], [.. programs.Select(Pin)]);
}
