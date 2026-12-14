using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;

namespace Ag1.Kernel.Execution;

/// <summary>
/// The tools the Kernel runs itself (design spec P4.4 contract 2; plan revision 36,
/// design notes K1): <c>task_state</c> and <c>todo</c>. They change journal state and
/// nothing else, so no tool host is asked and no process is launched. The names are the catalog's.
/// </summary>
internal static class KernelTools
{
    /// <summary>The task-state tool.</summary>
    public const string TaskState = "task_state";

    /// <summary>The todo tool.</summary>
    public const string Todo = "todo";

    /// <summary>The artifact tool (plan revision 38, S2).</summary>
    public const string Artifact = "artifact";

    /// <summary>The memory tool (plan revision 38, S3).</summary>
    public const string Memory = "memory";

    /// <summary>The episode tool (plan revision 38, S4).</summary>
    public const string Episode = "episode";

    /// <summary>The plan tool (plan revision 43, G4): it always asks, and its answer accepts or rejects the plan.</summary>
    public const string SubmitPlan = "submit_plan";

    /// <summary>The completion tool (plan revision 46, T1): its operation is the goal's completion transaction.</summary>
    public const string Complete = "complete";

    /// <summary>The tool host's <c>repo</c>, which needs <c>git.exe</c> pinned for the session (plan revision 49, E2).</summary>
    public const string Repo = "repo";

    /// <summary>The background jobs (plan revision 51, J1), run in T2 with each action's own effect.</summary>
    public const string Job = "job";

    /// <summary>The MCP search (plan revision 112, C11): the approved tools of the registered servers, read now.</summary>
    public const string McpSearch = "mcp_search";

    /// <summary>The MCP call (plan revision 112, C11): a Kernel tool whose operation sends one call through the Host.</summary>
    public const string McpCall = "mcp_call";

    /// <summary>GitHub's REST API, through the Host (plan revision 114, C13).</summary>
    public const string GitHub = "github";

    /// <summary>The desktop's preview of the page a model built (P9.0, plan revision 167), run through the Host.</summary>
    public const string Preview = "preview";

    /// <summary>A mockup the model drew, stored by the Host and shown on the session's mockup board (2026-12-10).</summary>
    public const string Mockup = "mockup";

    /// <summary>The tool host's internal <c>gitwire</c> (GitHub stage 2): the git half of a push, fetch, pull or clone, never in the model's catalog.</summary>
    public const string GitWire = "gitwire";

    /// <summary>The subagents (plan revision 52, T1): a Kernel tool whose operation runs the child.</summary>
    public const string Task = "task";

    /// <summary>The name <c>git.exe</c> is pinned under, and the program asked of the toolchain grants.</summary>
    public const string GitPinned = "program:git.exe", GitProgram = "git.exe";

    /// <summary>The summary of a compaction (plan revision 48, C7): run only as the harness's <c>compaction.summary</c>.</summary>
    public const string SubmitSummary = "submit_summary";

    /// <summary>The verification tool (plan revision 40, C3), a tool host tool the Kernel prepares.</summary>
    public const string Check = "check";

    /// <summary>The kind of <c>check</c> that asks for an independent review of the goal's work (2026-12-10), which the Kernel runs.</summary>
    public const string ReviewKind = "review";

    /// <summary>The reviewer's closing tool (2026-12-10): a Kernel tool, offered only to a reviewer.</summary>
    public const string Verdict = "verdict";

    /// <summary>What the journal calls the reviewer's read of a file its verdict cites (2026-12-10).</summary>
    public const string VerdictReadKind = "verdict.read";

    /// <summary>The tool host's internal detection of the verifier markers (plan revision 40, C1).</summary>
    public const string Detect = "detect";

    /// <summary>What the journal calls a check's detection (C1).</summary>
    public const string DetectKind = "verify.detect";

    /// <summary>What the journal calls a check that cannot run (plan revision 41, R7).</summary>
    public const string CheckRefusedKind = "check.refused";

    /// <summary>What the journal calls the check of the files the best episodes cite (plan revision 38, R6).</summary>
    public const string HealthKind = "episode.health";

    /// <summary>The tool host's internal hashing tool, run by the dry run that checks <c>file:</c> references (K4).</summary>
    public const string Digest = "digest";

    /// <summary>What the journal calls that dry run.</summary>
    public const string VerifyKind = "task_state.verify";

    /// <summary>What the journal calls the check of the files the tail names, made before each request (plan revision 38, S6).</summary>
    public const string FreshnessKind = "context.freshness";

    /// <summary>The most paths one <c>digest</c> run hashes (revision 38: 16 memory entries of up to 8 sources).</summary>
    public const int MaxDigestPaths = 128;

    private const string FilePrefix = "file:";
    private const string DigestMark = "@sha256:";

    /// <summary>
    /// The tool host's <c>digest</c> as an operation's tool: read-only, in tier T1, never in the model's catalog. Its
    /// schema is what the tool host reads: up to 128 paths.
    /// </summary>
    public static readonly ToolCatalogEntry DigestEntry = CreateDigestEntry();

    /// <summary>The tool host's internal <c>identity</c>, for the repetition guard's target (plan revision 47, R10).</summary>
    public static readonly ToolCatalogEntry IdentityEntry = CreateIdentityEntry();

    /// <summary>The internal <c>detect</c>, which only the Kernel calls, contained and read-only.</summary>
    public static readonly ToolCatalogEntry DetectEntry = CreateDetectEntry();

    /// <summary>The tool host's internal <c>restore</c>, the write of an undo (plan revision 50, U3), in tier T2.</summary>
    public static readonly ToolCatalogEntry RestoreEntry = CreateRestoreEntry();

    /// <summary>The tool host's <c>gitwire</c> as an operation's tool (GitHub stage 2): each call names its own effect and tier.</summary>
    public static readonly ToolCatalogEntry GitWireEntry = CreateGitWireEntry();

    /// <summary>Whether the Kernel runs <paramref name="tool"/> itself.</summary>
    public static bool Runs(string tool) => tool is TaskState or Todo or Artifact or Memory or Episode or SubmitPlan or Complete or SubmitSummary or Task or McpSearch or McpCall or GitHub or Preview or Mockup or Verdict;

    /// <summary>
    /// The <c>file:</c> references among a <c>task_state</c> call's sources, as path and the digest they name, in the
    /// order given, every one of them: a path cited twice is checked against both digests (K4). Only <c>add</c> and
    /// <c>update</c> take sources.
    /// </summary>
    public static IReadOnlyList<(string Path, string Sha256)> FileReferences(JsonElement arguments)
    {
        var found = new List<(string, string)>();
        Collect(arguments, found);

        // An episode's claims carry their own sources (revision 38, S4).
        if (arguments.TryGetProperty("claims", out JsonElement claims) && claims.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement claim in claims.EnumerateArray().Where(static claim => claim.ValueKind == JsonValueKind.Object))
            {
                Collect(claim, found);
            }
        }

        return found;
    }

    private static void Collect(JsonElement holder, List<(string, string)> found)
    {
        if (!holder.TryGetProperty("sources", out JsonElement sources) || sources.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (JsonElement source in sources.EnumerateArray())
        {
            if (source.GetString() is { } text && FileReference(text) is { } reference)
            {
                found.Add(reference);
            }
        }
    }

    /// <summary>The path and digest of a <c>file:</c> reference; null for any other.</summary>
    public static (string Path, string Sha256)? FileReference(string source) =>
        source.StartsWith(FilePrefix, StringComparison.Ordinal) && source.LastIndexOf(DigestMark, StringComparison.Ordinal) is int mark and > 0
            ? (source[FilePrefix.Length..mark], source[(mark + DigestMark.Length)..])
            : null;

    private static ToolCatalogEntry CreateDetectEntry()
    {
        using JsonDocument schema = JsonDocument.Parse("""{"type":"object","additionalProperties":false}""");
        return new ToolCatalogEntry(
            Detect,
            "List the verifier markers at the workspace root for a check.",
            schema.RootElement.Clone(),
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            DurableState.None,
            Egress: false,
            ResultBudgetBytes: 8 * 1024,
            TimeoutMsDefault: 30_000,
            TimeoutMsMax: 30_000,
            Phases: [GoalPhase.Planning, GoalPhase.Executing, GoalPhase.Verifying],
            RuleArguments: []);
    }

    private static ToolCatalogEntry CreateRestoreEntry()
    {
        using JsonDocument schema = JsonDocument.Parse("""
            {"type":"object","additionalProperties":false,"required":["path","expectedSha256"],"properties":{"path":{"type":"string","minLength":1},"expectedSha256":{"type":"string"},"contentBase64":{"type":"string"}}}
            """);
        return new ToolCatalogEntry(
            "restore",
            "Restore a file to its content before a change, for the owner's undo.",
            schema.RootElement.Clone(),
            ToolEffect.WriteWorkspace,
            ContainmentTier.Write,
            MutatesWorkspace: true,
            DurableState.Workspace,
            Egress: false,
            ResultBudgetBytes: 1024,
            TimeoutMsDefault: 30_000,
            TimeoutMsMax: 30_000,
            Phases: [GoalPhase.Executing, GoalPhase.Verifying],
            RuleArguments: []);
    }

    private static ToolCatalogEntry CreateIdentityEntry()
    {
        using JsonDocument schema = JsonDocument.Parse("""
            {"type":"object","additionalProperties":false,"required":["path"],"properties":{"path":{"type":"string","minLength":1}}}
            """);
        return new ToolCatalogEntry(
            "identity",
            "Read the identity of a call's target file for the repetition guard.",
            schema.RootElement.Clone(),
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            DurableState.None,
            Egress: false,
            ResultBudgetBytes: 1024,
            TimeoutMsDefault: 30_000,
            TimeoutMsMax: 30_000,
            Phases: [GoalPhase.Planning, GoalPhase.Executing, GoalPhase.Verifying],
            RuleArguments: []);
    }

    private static ToolCatalogEntry CreateGitWireEntry()
    {
        using JsonDocument schema = JsonDocument.Parse("""{"type":"object","required":["op"],"properties":{"op":{"type":"string","enum":["outgoing","haves","incoming"]}}}""");
        return new ToolCatalogEntry(
            GitWire,
            "Read what a push sends, or take in what a fetch brought, with the pinned git.",
            schema.RootElement.Clone(),
            ToolEffect.WriteWorkspace,
            ContainmentTier.Write,
            MutatesWorkspace: true,
            DurableState.Workspace,
            Egress: false,
            ResultBudgetBytes: 16 * 1024,
            TimeoutMsDefault: 300_000,
            TimeoutMsMax: 900_000,
            Phases: [GoalPhase.Planning, GoalPhase.Executing, GoalPhase.Verifying],
            RuleArguments: []);
    }

    private static ToolCatalogEntry CreateDigestEntry()
    {
        using JsonDocument schema = JsonDocument.Parse("""
            {"type":"object","additionalProperties":false,"required":["paths"],"properties":{"paths":{"type":"array","minItems":1,"maxItems":128,"items":{"type":"string","minLength":1}}}}
            """);
        return new ToolCatalogEntry(
            Digest,
            "Hash workspace files for the check of a task state's file: references.",
            schema.RootElement.Clone(),
            ToolEffect.Read,
            ContainmentTier.ReadOnly,
            MutatesWorkspace: false,
            DurableState.None,
            Egress: false,
            ResultBudgetBytes: 8 * 1024,
            TimeoutMsDefault: 30_000,
            TimeoutMsMax: 30_000,
            Phases: [GoalPhase.Planning, GoalPhase.Executing, GoalPhase.Verifying],
            RuleArguments: []);
    }
}
