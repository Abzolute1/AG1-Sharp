using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>task</c> tool (design spec P4.4 contract 14; plan revision 52, design notes
/// T1 to T12): a subagent, run as a session of its own within this call, that explores (reads, in the read-only
/// tier) or implements (changes the workspace and runs checks), starting from the prompt and this session's
/// references, never from its conversation. Its result is an artifact and a summary.
/// </summary>
internal sealed class TaskSpec : ToolSpec
{
    private const string Description =
        "Hand self-contained work to a subagent and get its answer. profile explore reads the workspace and runs read-only "
        + "commands; implement can also change files and run checks. It starts from your prompt and open task state, not this "
        + "conversation, so say everything it needs. It runs until it answers; turns, if you give it, caps its model requests. The "
        + "answer's start is returned, the whole in an artifact. To continue a subagent an interruption suspended (its sub_ id is "
        + "in the interrupted result and under <subagents>), call task with resumeFrom, the same profile and a prompt saying what "
        + "to do now. Task calls in one answer run at once, results in call order. claims: paths an implement subagent may write; "
        + "overlapping ones wait; none is the whole workspace. waitFor: stop the rest after that many succeed.";
    /// <summary>The most paths an implement subagent claims, as the journal takes them.</summary>
    private const int MaxClaims = 32;

    /// <summary>The longest claimed path, as the journal takes it.</summary>
    private const int MaxClaimLength = 260;

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["profile", "prompt"],
          "properties": {
            "profile": { "type": "string", "enum": ["explore", "implement"] },
            "prompt": { "type": "string", "minLength": 1, "maxLength": 20000 },
            "turns": { "type": "integer", "minimum": 1, "maximum": 25 },
            "resumeFrom": { "type": "string", "minLength": 1, "description": "A suspended subagent's sub_ id." },
            "claims": { "type": "array", "items": { "type": "string" } },
            "waitFor": { "type": "integer", "minimum": 1 }
          }
        }
        """;

    public TaskSpec()
        : base(Describe(ToolNames.Task, Description, InputSchema, ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, ["profile"])
            with
        { DurableState = DurableState.Session })
    {
    }

    public override string? Check(JsonElement arguments)
    {
        if (Text(arguments, "resumeFrom") is { } resume && !Domain.Ids.SubagentId.TryParse(resume, out _))
        {
            return "resumeFrom names a subagent, sub_ and 32 hex digits.";
        }

        if (!arguments.TryGetProperty("claims", out JsonElement claims))
        {
            return null;
        }

        if (Text(arguments, "profile") is not "implement")
        {
            return "claims are for an implement subagent: an explore subagent changes nothing.";
        }

        if (claims.GetArrayLength() is 0 or > MaxClaims)
        {
            return $"claims names 1 to {MaxClaims} paths.";
        }

        // Each claim is a workspace path as write and edit take one: a file, or a folder and everything in it.
        foreach (JsonElement claim in claims.EnumerateArray())
        {
            string text = claim.GetString()!.TrimEnd('/', '\\');
            if (text.Length > MaxClaimLength)
            {
                return $"A claim is at most {MaxClaimLength} characters.";
            }

            if (!WorkspacePath.TryParse(text, out _, out PathRefusal refusal))
            {
                return ForgivenPaths.Explain("claims", refusal);
            }
        }

        return null;
    }

    public override string Render(ToolReceipt receipt)
    {
        JsonElement data = receipt.Data;
        if (!data.TryGetProperty("subagent", out JsonElement subagent))
        {
            return data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append("subagent ").Append(subagent.GetString()).Append(' ').Append(Read(data, "outcome"));
        if (data.TryGetProperty("artifact", out JsonElement artifact))
        {
            text.Append("; its full answer is artifact ").Append(artifact.GetString());
        }

        text.Append('\n').Append(Read(data, "summary"));
        if (data.TryGetProperty("more", out JsonElement more) && more.TryGetInt32(out int rest) && rest > 0 && data.TryGetProperty("artifact", out JsonElement whole))
        {
            // The inline part is the start of the answer; the rest is read from the artifact (audit 2026-12-02 G6).
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"\n[{rest} more characters of the answer: artifact op read with id {whole.GetString()}]");
        }

        return text.ToString();
    }

    public override string RenderFailureDetail(ToolReceipt receipt) => receipt.Data.TryGetProperty("subagent", out _) ? Render(receipt) : string.Empty;

    private static string Read(JsonElement data, string name) => data.TryGetProperty(name, out JsonElement value) ? value.GetString() ?? string.Empty : string.Empty;
}
