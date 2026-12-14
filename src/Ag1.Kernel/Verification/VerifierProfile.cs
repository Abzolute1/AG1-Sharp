using System.Text.Json;

namespace Ag1.Kernel.Verification;

/// <summary>
/// One profile of contract 8's verifier catalog, as <c>verifiers.json</c> states it (plan revision 40, C1): its marker,
/// its build and test commands, its "no tests" rule and its protected globs.
/// </summary>
/// <param name="Id">The profile's id, which is its verifier's.</param>
/// <param name="MarkerNames">Root file names any one of which marks the profile.</param>
/// <param name="MarkerExtensions">Root file extensions any one of which marks it.</param>
/// <param name="NeedsCmakeDirectory">Whether it is active only with a configured CMake build directory.</param>
/// <param name="Build">Its build command; null when it has none.</param>
/// <param name="Test">Its test command.</param>
/// <param name="NoTestsRule"><c>contains</c>, <c>rust</c> or <c>go</c> (R4).</param>
/// <param name="NoTestsText">For <c>contains</c>, the text.</param>
/// <param name="ProtectedGlobs">The globs of the files a goal may not change unless it allows test changes.</param>
internal sealed record VerifierProfile(
    string Id,
    IReadOnlyList<string> MarkerNames,
    IReadOnlyList<string> MarkerExtensions,
    bool NeedsCmakeDirectory,
    VerifierCommand? Build,
    VerifierCommand Test,
    string NoTestsRule,
    string? NoTestsText,
    IReadOnlyList<string> ProtectedGlobs)
{
    /// <summary>Whether <c>.ag1s/verify.json</c> defines it (plan revision 42, R11); such a verifier awaits approval.</summary>
    public bool FromFile { get; init; }

    /// <summary>Whether it is marked whenever the file that defines it is present: it names no markers (R10).</summary>
    public bool MarkedAlways { get; init; }

    /// <summary>
    /// Expressions for a line of its output that names a failing test, the name in the group <c>test</c> (plan revision
    /// 55, E2). Only the salient lines of a <c>check</c> stub use them; they change nothing a check runs.
    /// </summary>
    public IReadOnlyList<string> FailedTests { get; init; } = [];

    /// <summary>Expressions for a line of its output that is a diagnostic, its file in the group <c>file</c> (E2).</summary>
    public IReadOnlyList<string> Diagnostics { get; init; } = [];

    /// <summary>
    /// How its test runner's output gives certified results (plan revision 60, B1); null for a profile whose runner's
    /// lines were never recorded and read, and for every <c>.ag1s/verify.json</c> profile.
    /// </summary>
    public ResultsFormat? Results { get; init; }

    /// <summary>
    /// Expressions whose group <c>count</c>, summed over the output, is how many tests a run ran (audit of 2026-12-02,
    /// G2); a completion whose test run ran fewer than the goal's baseline goes to the user's review. Built-in only.
    /// </summary>
    public IReadOnlyList<string> Totals { get; init; } = [];

    /// <summary>
    /// Whether it has a strength check (2026-12-10, the rigorous goal): its test command run in a copy of the project, unchanged and then once
    /// for each small change of its sources. Built-in only, and only where the tool host can make the changes: Node's JavaScript.
    /// </summary>
    public bool HasStrength { get; init; }

    public static VerifierProfile Read(JsonElement profile)
    {
        JsonElement markers = profile.GetProperty("markers");
        JsonElement noTests = profile.GetProperty("noTests");
        return new VerifierProfile(
            profile.GetProperty("id").GetString()!,
            Strings(markers, "names"),
            Strings(markers, "extensions"),
            markers.TryGetProperty("cmakeDirectory", out JsonElement cmake) && cmake.GetBoolean(),
            profile.TryGetProperty("build", out JsonElement build) ? VerifierCommand.Read(build) : null,
            VerifierCommand.Read(profile.GetProperty("test")),
            noTests.GetProperty("rule").GetString()!,
            noTests.TryGetProperty("text", out JsonElement text) ? text.GetString() : null,
            Strings(profile, "protectedGlobs"))
        {
            FailedTests = profile.TryGetProperty("failures", out JsonElement failures) ? Strings(failures, "tests") : [],
            Diagnostics = profile.TryGetProperty("failures", out JsonElement found) ? Strings(found, "diagnostics") : [],
            Results = ResultsFormat.Read(profile),
            Totals = Strings(profile, "totals"),
            HasStrength = profile.TryGetProperty("strength", out JsonElement strength) && strength.ValueKind == JsonValueKind.True,
        };
    }

    private static string[] Strings(JsonElement holder, string name) =>
        holder.TryGetProperty(name, out JsonElement list) ? [.. list.EnumerateArray().Select(static item => item.GetString()!)] : [];
}
