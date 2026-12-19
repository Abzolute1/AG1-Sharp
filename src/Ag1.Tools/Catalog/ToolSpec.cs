using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;
using Ag1.Tools.Schema;

namespace Ag1.Tools.Catalog;

/// <summary>
/// One tool: its catalog entry and the three things that depend on which tool it is — the checks its schema
/// cannot express, how a call is described to an approver, and how a receipt is shown to the model.
/// </summary>
internal abstract class ToolSpec
{
    /// <summary>The phases in which a tool that changes nothing is offered.</summary>
    protected static readonly IReadOnlyList<GoalPhase> EveryWorkingPhase = [GoalPhase.Planning, GoalPhase.Executing, GoalPhase.Verifying];

    /// <summary>The phases in which a tool that changes the workspace is offered.</summary>
    protected static readonly IReadOnlyList<GoalPhase> ChangingPhases = [GoalPhase.Executing, GoalPhase.Verifying];

    protected ToolSpec(ToolCatalogEntry entry)
    {
        Entry = entry with { CompactDescription = CompactDescriptions.For(entry.Name) };
        Schema = JsonSchema.Compile(entry.InputSchema);
    }

    public ToolCatalogEntry Entry { get; }

    public JsonSchema Schema { get; }

    /// <summary>Whether a call is computed in the read-only tier before it is made (the tools that change a file).</summary>
    public virtual bool HasPreview => false;

    /// <summary>What is wrong with arguments that passed the schema; null when nothing is.</summary>
    public virtual string? Check(JsonElement arguments) => null;

    /// <summary>
    /// The path argument the catalog forgives before the schema (plan revision 76, C20), and whether the tool may go
    /// without it; null for a tool with none.
    /// </summary>
    public virtual (string Name, bool Optional)? ForgivenPath => null;

    /// <summary>
    /// The arguments with the words models commonly write for a value of an enum put in the schema's own words, before the schema
    /// judges them and before they are made canonical, so the call is recorded as it is understood; null when nothing needs it.
    /// </summary>
    public virtual JsonDocument? Normalize(JsonElement arguments) => null;

    /// <summary>
    /// What a user rule sees for a rule argument the call leaves out: the value the tool will use. Null when
    /// leaving it out stands for no single value, and then no rule that names the argument matches.
    /// </summary>
    public virtual string? RuleDefault(string argument) => null;

    /// <summary>
    /// For a tool with an egress path: the origins a call with these arguments may reach through the Host, which
    /// its approver is shown (design spec §7.6, "Authority"). Null for a tool without one. A tool with an
    /// egress path that names none can reach nothing: every request it makes is refused.
    /// </summary>
    public virtual IReadOnlyList<string>? Origins(JsonElement arguments) => null;

    /// <summary>How long a call with these arguments may run.</summary>
    public virtual int TimeoutMs(JsonElement arguments) => Entry.TimeoutMsDefault;

    /// <summary>The state this call changes that may outlive the session; the tool's own unless its arguments decide it.</summary>
    public virtual DurableState DurableStateOf(JsonElement arguments) => Entry.DurableState;

    /// <summary>The call as labelled values. The default lists every argument under its own name.</summary>
    /// <summary>What the call starts, for a tool that starts a process; null for every other tool (plan revision 29).</summary>
    public virtual CommandBinding? Command(JsonElement arguments, ToolHostEnvironment environment) => null;

    public virtual IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview) =>
        [.. arguments.EnumerateObject().Select(static member => new ApprovalField(member.Name, member.Value.ValueKind == JsonValueKind.String ? member.Value.GetString()! : member.Value.GetRawText()))];

    /// <summary>The text the model is shown for a receipt without an error.</summary>
    public abstract string Render(ToolReceipt receipt);

    /// <summary>The file a receipt's result shows lines of; none by default.</summary>
    public virtual ResultSource? Source(ToolReceipt receipt) => null;

    /// <summary>What a receipt that succeeded amounts to when it is not simply complete (C22); null by default.</summary>
    public virtual ToolLevel? Level(ToolReceipt receipt) => null;

    /// <summary>The web pages a receipt's call drew on, for display (C21); none by default.</summary>
    public virtual IReadOnlyList<WebPageSource> WebSources(ToolReceipt receipt) => [];

    /// <summary>What a failed receipt of this tool adds to the error line; empty by default.</summary>
    public virtual string RenderFailureDetail(ToolReceipt receipt) => string.Empty;

    /// <summary>
    /// Whether a failure is told to the model in its plain words alone, without its class and internal code (the web tools, 2026-12-03:
    /// a code such as <c>AG1-EGR-006</c> is never the reason a model is given). The receipt keeps the code for the record.
    /// </summary>
    public virtual bool PlainFailures => false;

    /// <summary>A catalog entry with the bounds every tool of this phase shares.</summary>
    protected static ToolCatalogEntry Describe(
        string name,
        string description,
        string schema,
        ToolEffect effect,
        ContainmentTier minTier,
        bool mutatesWorkspace,
        int resultBudgetBytes,
        IReadOnlyList<GoalPhase> phases,
        IReadOnlyList<string> ruleArguments)
    {
        using JsonDocument document = JsonDocument.Parse(schema);
        return new ToolCatalogEntry(
            name,
            description,
            document.RootElement.Clone(),
            effect,
            minTier,
            mutatesWorkspace,
            DurableState.None,
            Egress: false,
            resultBudgetBytes,
            ToolLimits.TimeoutMs,
            ToolLimits.MaxTimeoutMs,
            phases,
            ruleArguments);
    }

    /// <summary>The value of a string argument, or null when the call does not give it.</summary>
    protected static string? Text(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>
    /// The durable state a write to the path argument <paramref name="name"/> changes: the workspace's, when it names the
    /// verifier configuration <c>.ag1s/verify.json</c> (SI-07, rule F-4; plan revision 118, design notes C17),
    /// and none otherwise. The match is lexical, over a path that passed §7.7's rules (no dot component, no trailing dot or
    /// space), with case ignored as Windows ignores it. What guards the verifiers whatever wrote the file is their activation,
    /// bound to their definition (P4.4 contract 8).
    /// </summary>
    protected static DurableState VerifierConfigStateOf(JsonElement arguments, string name) =>
        WorkspacePath.TryParse(Text(arguments, name), out WorkspacePath? path, out _)
        && path.Components is [{ } folder, { } file]
        && string.Equals(folder, ".ag1s", StringComparison.OrdinalIgnoreCase)
        && string.Equals(file, "verify.json", StringComparison.OrdinalIgnoreCase)
            ? DurableState.Workspace
            : DurableState.None;

    /// <summary>What is wrong with an optional workspace path argument; null when it is absent or well-formed.</summary>
    protected static string? CheckPath(JsonElement arguments, string name) =>
        Text(arguments, name) is { } path && !WorkspacePath.TryParse(path, out _, out PathRefusal refusal)
            ? ForgivenPaths.Explain(name, refusal)
            : null;
}
