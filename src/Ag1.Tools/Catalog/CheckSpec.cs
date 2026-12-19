using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Tools.Data;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>check</c> tool (design spec P4.4 contract 8; plan revision 40, design notes C3):
/// runs an active verifier's build or test, in T2, and the Kernel records a verification receipt of it. The model names
/// a verifier and a kind and never a command; the Kernel resolves the command from the verifier and binds it into the
/// action digest, and the tool host runs nothing else.
/// </summary>
internal sealed class CheckSpec : ToolSpec
{
    private const string Description =
        "Run a goal's verifier, its build or test, and record a receipt for complete to cite. verifier is its id (dotnet, node, rust, go, python or cmake), left "
        + "out when only one has that kind; its own command runs, inside the toolchains the owner granted. Passed only for a run "
        + "that exited 0, was not stopped, kept all its output and found tests; otherwise Failed, NoTests, TimedOut or Inconclusive. "
        + "The receipt is evidence only of the sources it ran on: any later change makes it stale, and a run that changed the "
        + "sources itself (a generated file, a cache the defaults keep) is never current; list such outputs in .ag1s/ignore before "
        + "the goal starts. release names leased artifacts to release. timeoutMs default 300,000.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["kind"],
          "properties": {
            "kind": { "type": "string", "enum": ["build", "test", "strength", "review"] },
            "verifier": { "type": "string", "minLength": 1, "maxLength": 64 },
            "timeoutMs": { "type": "integer", "minimum": 1000, "maximum": 1800000 },
            "release": { "type": "array", "maxItems": 16, "items": { "type": "string", "minLength": 1, "maxLength": 64 } }
          }
        }
        """;

    public CheckSpec()
        : base(Describe(ToolNames.Check, Description, InputSchema, ToolEffect.Execute, ContainmentTier.Write, mutatesWorkspace: true, ToolLimits.LargeResultBytes, EveryWorkingPhase, ["kind", "verifier"]) with
        {
            // A verifier's own limits, not shell's (C3).
            TimeoutMsDefault = DefaultTimeoutMs,
            TimeoutMsMax = MaxTimeoutMs,
        })
    {
    }

    /// <summary>Why a check the sandbox stopped can fail where shell passed: shell may run again with the user's rights, a check never does.</summary>
    internal const string NeverRerun =
        "The sandbox stopped this check, at least in part, so its failure alone is no evidence against the code; a check is never run again with the user's full rights, "
        + "so where shell passed only in such a rerun, the check fails until the work no longer needs what the sandbox blocks.";

    /// <summary>A verifier's time limit unless the call gives another, and the most it may give.</summary>
    public const int DefaultTimeoutMs = 300_000, MaxTimeoutMs = 1_800_000;

    /// <summary>A strength check's time limit unless the call gives another (2026-12-10): it runs the tests once for each change it makes.</summary>
    public const int StrengthTimeoutMs = 900_000;

    public override int TimeoutMs(JsonElement arguments) =>
        arguments.TryGetProperty("timeoutMs", out JsonElement given) && given.ValueKind == JsonValueKind.Number ? given.GetInt32()
        : arguments.TryGetProperty("kind", out JsonElement kind) && kind.ValueKind == JsonValueKind.String && kind.ValueEquals(Domain.Tools.VerifierKinds.Strength) ? StrengthTimeoutMs
        : DefaultTimeoutMs;

    /// <summary>Include the output line for a saved prefix, so it cannot be mistaken for a complete log.</summary>
    public override string RenderFailureDetail(ToolReceipt receipt) =>
        ToolJson.ReadData<ShellData>(receipt.Data) is { OutputLimit: true, Kept: true } ? Render(receipt) : string.Empty;

    /// <summary>How the run ended: the exit code, whether it was stopped, and the end of its output.</summary>
    public override string Render(ToolReceipt receipt)
    {
        if (StrengthData.Has(receipt.Data))
        {
            // A strength check's figure and every change its tests did not notice, in words (2026-12-10).
            return ToolJson.ReadData<StrengthData>(receipt.Data) is { } strength ? strength.Render() : receipt.Data.GetRawText();
        }

        if (ToolJson.ReadData<ShellData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"exit code: {(data.ExitCode is { } exit ? exit.ToString(CultureInfo.InvariantCulture) : "none")}");
        text.Append(data.TimedOut ? "; stopped at its time limit" : data.OutputLimit ? "; exceeded the output limit" : string.Empty).Append('\n');
        // Saved output is shown by the Kernel, from the artifact that holds it (2026-12-11).
        text.Append(CultureInfo.InvariantCulture, $"output: {data.OutputBytes} bytes, sha256 {data.OutputSha256}; {(data.Kept == true ? Domain.Tools.KeptOutputWords.Description(data.OutputLimit) + "\n" : "the end of it:\n")}");
        string tail = data.Kept == true ? string.Empty : Domain.Tools.OutputText.Terminal(data.Tail);
        text.Append(tail);

        // What the sandbox did, as shell tells it (2026-12-10: a test that failed only here read as the code's own failure).
        if (data.Note is { Length: > 0 } note)
        {
            text.Append(data.Kept == true || tail.EndsWith('\n') ? string.Empty : "\n").Append("note: ").Append(note);
            if (data.Blocked is not null)
            {
                text.Append(' ').Append(NeverRerun);
            }
        }

        return text.ToString();
    }
}
