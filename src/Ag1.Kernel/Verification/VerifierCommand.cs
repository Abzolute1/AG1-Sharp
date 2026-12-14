using System.Text.Json;

namespace Ag1.Kernel.Verification;

/// <summary>A profile's command: the program file it runs and its arguments, with <c>{script}</c> and <c>{dir}</c> filled at detection.</summary>
/// <param name="Program">The program's file name, resolved inside the granted toolchains (C2).</param>
/// <param name="Arguments">The argument vector after the program.</param>
/// <param name="ScriptFrom">For Node's build: the scripts tried in order for <c>{script}</c> (R1).</param>
internal sealed record VerifierCommand(string Program, IReadOnlyList<string> Arguments, IReadOnlyList<string> ScriptFrom)
{
    public static VerifierCommand Read(JsonElement command) => new(
        command.GetProperty("program").GetString()!,
        [.. command.GetProperty("arguments").EnumerateArray().Select(static argument => argument.GetString()!)],
        command.TryGetProperty("scriptFrom", out JsonElement scripts) ? [.. scripts.EnumerateArray().Select(static script => script.GetString()!)] : []);
}
