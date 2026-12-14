using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>memory</c> tool (design spec P4.4 contract 4; plan revision 38, design notes
/// S3). A Kernel tool: it changes one of the two versioned memory documents in the journal and nothing else. A call's
/// durable state is its scope's, so fixed rule F-4 asks for a workspace write in a tainted session and for every user
/// write.
/// </summary>
internal sealed class MemorySpec : ToolSpec
{
    private const string Description =
        "For what later sessions should know. "
        + "scope workspace (the default) is this project, shown in <memory>: builds, tests, conventions, what broke and why; "
        + "when the user asks you to remember something about them, or says always, never, I prefer or from now on, "
        + "add it with scope user in their words: once approved, it is in <owner_preferences> in every request of every session. "
        + "Save only what you confirmed. add takes text; update, archive, restore take id; query filters list. "
        + "sources: file:<path>@sha256:<hex>, artifact:<id>. At most 40 per scope. If another session wrote first: list, then retry.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["op"],
          "properties": {
            "op": { "type": "string", "enum": ["add", "update", "archive", "restore", "list"] },
            "scope": { "type": "string", "enum": ["workspace", "user"] },
            "id": { "type": "string", "minLength": 1, "maxLength": 64, "description": "mem_..., for update, archive." },
            "kind": { "type": "string", "enum": ["decision", "style", "breakage", "fact"] },
            "text": { "type": "string", "minLength": 1, "maxLength": 400 },
            "priority": { "type": "string", "enum": ["core", "normal"] },
            "component": { "type": "string", "minLength": 1, "maxLength": 100 },
            "sources": { "type": "array", "maxItems": 8, "items": { "type": "string", "minLength": 1, "maxLength": 1200 } },
            "query": { "type": "string", "minLength": 1, "maxLength": 200 }
          }
        }
        """;

    private static readonly string[] Changes = ["kind", "text", "priority", "component", "sources"];

    public MemorySpec()
        : base(Describe(ToolNames.Memory, Description, InputSchema, ToolEffect.StateOnly, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, ["op", "scope"])
            with
        { DurableState = DurableState.Workspace })
    {
    }

    public override string? Check(JsonElement arguments)
    {
        string op = Text(arguments, "op")!;
        return op switch
        {
            "add" => Members.Check(arguments, op, ["text"], ["op", "scope", "kind", "text", "priority", "component", "sources"], null),
            "update" => Members.Check(arguments, op, ["id"], ["op", "scope", "id", .. Changes], Changes),
            "archive" or "restore" => Members.Check(arguments, op, ["id"], ["op", "scope", "id"], null),
            _ => Members.Check(arguments, op, [], ["op", "scope", "query"], null),
        };
    }

    /// <summary>A write's durable state is its scope's; a list changes nothing.</summary>
    public override DurableState DurableStateOf(JsonElement arguments) => (Text(arguments, "op"), Text(arguments, "scope")) switch
    {
        ("list", _) => DurableState.None,
        (_, "user") => DurableState.User,
        _ => DurableState.Workspace,
    };

    /// <summary>
    /// What the user is asked about (owner memory of 2026-12-12): for a write about them, first the exact text that will be given to every
    /// session from then on, under words that say so, then the call's other fields as they are. A user write is the guard against content
    /// from outside planting a standing instruction, so the text is shown whole, never cut or reworded.
    /// </summary>
    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview)
    {
        IReadOnlyList<ApprovalField> fields = base.Describe(arguments, environment, preview);
        return string.Equals(Text(arguments, "scope"), "user", StringComparison.Ordinal) && Text(arguments, "text") is { } text
            ? [new ApprovalField(SavedForEverySession, text), .. fields.Where(static field => !string.Equals(field.Label, "text", StringComparison.Ordinal))]
            : fields;
    }

    /// <summary>The name of the approval's field that holds the exact text of a write about the user.</summary>
    public const string SavedForEverySession = "Kept about you and given to the model in every session";

    public override string Render(ToolReceipt receipt) => receipt.Data.GetRawText();
}
