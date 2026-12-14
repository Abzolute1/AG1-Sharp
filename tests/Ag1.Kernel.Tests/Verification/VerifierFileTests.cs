using System.Security.Cryptography;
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
/// <c>.ag1s/verify.json</c> before goals exist (design spec P4.4 contract 8; plan revision 42, C7, R9 to R12): its
/// verifiers, in a profile's shape and limits, add to or replace the built-in ones and await approval, never active;
/// its digest is in the config digest; an invalid file refuses every check and never falls back to the built-in ones.
/// </summary>
public sealed class VerifierFileTests
{
    private static readonly string[] Programs = ["dotnet.exe", "go.exe"];

    private const string Lint = """{"verifiers":[{"id":"lint","test":{"program":"eslint.cmd","arguments":["."]}}]}""";

    [Fact]
    public void A_file_verifier_is_parsed_with_its_markers_commands_rule_and_globs()
    {
        VerifierFile file = Read("""
            {"verifiers":[{"id":"make.test","markers":{"names":["Makefile"],"extensions":[".mk"],"cmakeDirectory":false},
              "build":{"program":"make.exe","arguments":["all",""]},"test":{"program":"make.exe","arguments":["check"]},
              "noTests":{"rule":"contains","text":"nothing to test"},"protectedGlobs":["tests/**"]},
             {"id":"go-alt","test":{"program":"go.exe","arguments":[]},"noTests":{"rule":"go"}}]}
            """)!;

        VerifierProfile make = file.Profiles[0];
        Assert.Equal(("make.test", true, false), (make.Id, make.FromFile, make.MarkedAlways));
        Assert.Equal(["Makefile"], make.MarkerNames);
        Assert.Equal([".mk"], make.MarkerExtensions);
        Assert.Equal("make.exe", make.Build!.Program);
        Assert.Equal(["all", string.Empty], make.Build.Arguments);
        Assert.Equal(("contains", "nothing to test"), (make.NoTestsRule, make.NoTestsText));
        Assert.Equal(["tests/**"], make.ProtectedGlobs);
        VerifierProfile alt = file.Profiles[1];
        Assert.Equal((true, "go", (VerifierCommand?)null), (alt.MarkedAlways, alt.NoTestsRule, alt.Build));
        Assert.Equal("none", Read("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[]}}]}""")!.Profiles[0].NoTestsRule);
    }

    [Theory]
    [InlineData("not json", "it is not JSON")]
    [InlineData("""[]""", "the file is not an object")]
    [InlineData("""{"verifiers":[],"more":1}""", "the file has the unknown member more")]
    [InlineData("""{"verifiers":[]}""", "it defines 0 verifiers; it may define 1 to 16")]
    [InlineData("""{"verifiers":{}}""", "the file has no verifiers of the right kind")]
    [InlineData("""{"verifiers":[{"test":{"program":"x.exe","arguments":[]}}]}""", "verifier 1 has no id of the right kind")]
    [InlineData("""{"verifiers":[{"id":"Lint","test":{"program":"x.exe","arguments":[]}}]}""", "verifier 1's id Lint is not 1 to 64 lower-case")]
    [InlineData("""{"verifiers":[{"id":"","test":{"program":"x.exe","arguments":[]}}]}""", "verifier 1's id is not a string of 1 to 64 characters")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[]},"shell":"pwsh"}]}""", "verifier 1 has the unknown member shell")]
    [InlineData("""{"verifiers":[{"id":"x"}]}""", "verifier x has no test of the right kind")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"C:/tools/x.exe","arguments":[]}}]}""", "program C:/tools/x.exe is not a bare file name ending in .exe or .cmd")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"..\\x.exe","arguments":[]}}]}""", "is not a bare file name ending in .exe or .cmd")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.bat","arguments":[]}}]}""", "program x.bat is not a bare file name")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":".exe","arguments":[]}}]}""", "program .exe is not a bare file name")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":["a\u0000b"]}}]}""", "verifier x's test's arguments holds")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[1]}}]}""", "holds something that is not a string")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[],"cwd":"src"}}]}""", "verifier x's test has the unknown member cwd")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[]},"noTests":{"rule":"regex","text":"."}}]}""", "noTests rule regex is not contains, rust or go")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[]},"noTests":{"rule":"contains"}}]}""", "has a text exactly when its rule is contains")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[]},"noTests":{"rule":"rust","text":"x"}}]}""", "has a text exactly when its rule is contains")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[]},"protectedGlobs":["tests//**"]}]}""", "protected globs holds tests//**")]
    [InlineData("""{"verifiers":[{"id":"x","markers":{"names":["a/b"]},"test":{"program":"x.exe","arguments":[]}}]}""", "marker names holds a/b")]
    [InlineData("""{"verifiers":[{"id":"x","markers":{"extensions":["mk"]},"test":{"program":"x.exe","arguments":[]}}]}""", "marker extensions holds mk")]
    [InlineData("""{"verifiers":[{"id":"x","markers":{"cmakeDirectory":"yes"},"test":{"program":"x.exe","arguments":[]}}]}""", "cmakeDirectory is not true or false")]
    [InlineData("""{"verifiers":[{"id":"x","markers":[],"test":{"program":"x.exe","arguments":[]}}]}""", "verifier x's markers is not an object")]
    [InlineData("""{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[]}},{"id":"x","test":{"program":"y.exe","arguments":[]}}]}""", "the verifier x is defined twice")]
    [InlineData("""{"verifiers":[{"id":"x","id":"y","test":{"program":"x.exe","arguments":[]}}]}""", "it is not JSON")]
    public void A_file_outside_its_shape_or_limits_is_invalid_and_says_why(string text, string problem)
    {
        Assert.Null(VerifierFile.Read(Detected(text), out string? found));
        Assert.StartsWith(".ag1s/verify.json is invalid: ", found, StringComparison.Ordinal);
        Assert.Contains(problem, found, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_count_limit_holds_at_its_bound_and_fails_one_above_it()
    {
        Assert.NotNull(Read(Verifiers(16)));
        Assert.Contains("it defines 17 verifiers", Problem(Verifiers(17)), StringComparison.Ordinal);
        Assert.NotNull(Read(Arguments(64, 1024)));
        Assert.Contains("arguments is not a list of at most 64", Problem(Arguments(65, 1)), StringComparison.Ordinal);
        Assert.Contains("arguments holds", Problem(Arguments(1, 1025)), StringComparison.Ordinal);
        Assert.NotNull(Read(Id(new string('a', 64))));
        Assert.Contains("is not a string of 1 to 64 characters", Problem(Id(new string('a', 65))), StringComparison.Ordinal);
    }

    [Fact]
    public void What_the_detection_could_not_read_is_invalid_and_no_file_is_no_file()
    {
        Assert.Null(VerifierFile.Read(Detected(null), out string? none));
        Assert.Null(none);
        Assert.Null(VerifierFile.Read(Parse("""{"markers":[],"verifyFile":{"bytes":70000,"sha256":null,"text":null,"problem":"it is larger than 65536 bytes"}}"""), out string? large));
        Assert.Equal(".ag1s/verify.json is invalid: it is larger than 65536 bytes", large);
        Assert.Null(VerifierFile.Read(Parse("""{"verifyFile":{"bytes":3,"sha256":"00","text":"{}","problem":null}}"""), out string? digest));
        Assert.Contains("its digest as detected is malformed", digest, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_verifier_awaits_approval_whether_it_adds_or_replaces_and_the_built_ins_it_leaves_stay()
    {
        string replacing = """{"verifiers":[{"id":"dotnet","test":{"program":"dotnet.exe","arguments":["test","--no-build"]}},{"id":"lint","test":{"program":"eslint.cmd","arguments":["."]}},{"id":"never","markers":{"names":["absent.txt"]},"test":{"program":"x.exe","arguments":[]}}]}""";
        VerifierSet set = VerifierSet.Resolve(Detected(replacing, "App.csproj", "go.mod"), Environment());

        Assert.Equal(["go build", "go test"], set.Definitions.Select(static definition => definition.Id + " " + definition.Kind), StringComparer.Ordinal);
        Assert.Equal(["dotnet", "lint"], set.Awaiting, StringComparer.Ordinal);
        Assert.Null(set.Find("dotnet", "test", out ToolException? awaiting));
        Assert.Equal(ErrorCodes.VerifierUnavailable, awaiting!.Code);
        Assert.Equal("The verifier dotnet is defined by .ag1s/verify.json and awaits the owner's approval of its definition; it becomes active when a goal pins it with that approval.", awaiting.Message);
        Assert.Null(set.Find("lint", "build", out ToolException? lint));
        Assert.Equal(ErrorCodes.VerifierUnavailable, lint!.Code);
        Assert.Equal(("go", "test"), (set.Find(null, "test", out _)!.Id, "test"));
        Assert.Null(set.Find("never", "test", out ToolException? unmarked));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid, unmarked!.Code);

        VerifierSet none = VerifierSet.Resolve(Detected(replacing, "App.csproj"), Environment());
        Assert.Null(none.Find(null, "test", out ToolException? nothing));
        Assert.Contains("the active ones are: none; awaiting the owner's approval, from .ag1s/verify.json: dotnet, lint.", nothing!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_file_digest_is_in_the_config_digest_so_any_change_of_the_file_changes_it()
    {
        VerifierSet without = VerifierSet.Resolve(Detected(null, "go.mod"), Environment());
        VerifierSet with = VerifierSet.Resolve(Detected(Lint, "go.mod"), Environment());
        VerifierSet changed = VerifierSet.Resolve(Detected(Lint + " ", "go.mod"), Environment());

        Sha256Digest file = new(SHA256.HashData(Encoding.UTF8.GetBytes(Lint)));
        Assert.Equal(file, with.FileDigest);
        Assert.Null(without.FileDigest);
        Assert.Equal(with.Definitions.Select(static definition => definition.Digest), without.Definitions.Select(static definition => definition.Digest));
        Assert.Equal(with.ConfigDigest(file), with.ConfigDigest());
        Assert.Equal(without.ConfigDigest(null), without.ConfigDigest());
        Assert.NotEqual(without.ConfigDigest(), with.ConfigDigest());
        Assert.NotEqual(with.ConfigDigest(), changed.ConfigDigest());
    }

    [Fact]
    public void An_invalid_file_refuses_every_check_and_never_falls_back_to_the_built_in_verifiers()
    {
        VerifierSet set = VerifierSet.Resolve(Detected("""{"verifiers":[{"id":"dotnet"}]}""", "App.csproj", "go.mod"), Environment());

        Assert.Empty(set.Definitions);
        Assert.All(new[] { ("go", "test"), ("dotnet", "build"), ((string?)null, "test") }, call =>
        {
            Assert.Null(set.Find(call.Item1, call.Item2, out ToolException? refused));
            Assert.Equal(ErrorCodes.VerifierFileInvalid, refused!.Code);
            Assert.Equal(".ag1s/verify.json is invalid: verifier dotnet has no test of the right kind. No check runs until it is fixed or removed.", refused.Message);
        });
    }

    private static VerifierFile? Read(string text) => VerifierFile.Read(Detected(text), out string? problem) ?? throw new InvalidOperationException(problem);

    private static string Problem(string text)
    {
        Assert.Null(VerifierFile.Read(Detected(text), out string? problem));
        return problem!;
    }

    private static string Verifiers(int count) =>
        "{\"verifiers\":[" + string.Join(',', Enumerable.Range(0, count).Select(static n => "{\"id\":\"v" + n + "\",\"test\":{\"program\":\"x.exe\",\"arguments\":[]}}")) + "]}";

    private static string Arguments(int count, int length) =>
        """{"verifiers":[{"id":"x","test":{"program":"x.exe","arguments":[""" + string.Join(',', Enumerable.Repeat("\"" + new string('a', length) + "\"", count)) + "]}}]}";

    private static string Id(string id) => "{\"verifiers\":[{\"id\":\"" + id + "\",\"test\":{\"program\":\"x.exe\",\"arguments\":[]}}]}";

    private static ToolHostEnvironment Environment() =>
        new([ContainmentTier.ReadOnly, ContainmentTier.Write], [.. Programs.Select(static program => ScriptedToolHost.Pinned(VerifierSet.ProgramPrefix + program, "C:/toolchains/" + program))]);

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>What <c>detect</c> reports for these root markers and, unless it is null, this <c>.ag1s/verify.json</c>.</summary>
    private static JsonElement Detected(string? verify, params string[] markers)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("markers");
            foreach (string marker in markers)
            {
                writer.WriteStringValue(marker);
            }

            writer.WriteEndArray();
            writer.WriteStartArray("scripts");
            writer.WriteEndArray();
            writer.WriteStartArray("cmakeDirectories");
            writer.WriteEndArray();
            if (verify is null)
            {
                writer.WriteNull("verifyFile");
            }
            else
            {
                byte[] bytes = Encoding.UTF8.GetBytes(verify);
                writer.WriteStartObject("verifyFile");
                writer.WriteNumber("bytes", bytes.Length);
                writer.WriteString("sha256", Convert.ToHexStringLower(SHA256.HashData(bytes)));
                writer.WriteString("text", verify);
                writer.WriteNull("problem");
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Parse(Encoding.UTF8.GetString(buffer.ToArray()));
    }
}
