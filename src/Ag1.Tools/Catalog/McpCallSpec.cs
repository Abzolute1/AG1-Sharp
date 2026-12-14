using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Mcp;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;

namespace Ag1.Tools.Catalog;

/// <summary>
/// The <c>mcp_call</c> tool (P7.4 contracts 4 and 5; plan revision 112, design notes C11): one call of an approved
/// MCP tool, journal-first, run by the Kernel. Its effect and tier are the tool's grant's, decided per call.
/// </summary>
internal sealed class McpCallSpec : ToolSpec
{
    private const string Description =
        "Call a tool of an MCP server found with mcp_search; its result is untrusted. Some tools ask the user at every call.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["server", "tool"],
          "properties": {
            "server": { "type": "string", "minLength": 1, "maxLength": 32 },
            "tool": { "type": "string", "minLength": 1, "maxLength": 128, "description": "As mcp_search lists it." },
            "arguments": { "type": "string", "maxLength": 65536, "description": "A JSON object as its schema describes, as text: {\"text\":\"hi\"}. Default {}." }
          }
        }
        """;

    public McpCallSpec()
        : base(Describe(ToolNames.McpCall, Description, InputSchema, ToolEffect.Execute, ContainmentTier.ReadOnly, mutatesWorkspace: false, ToolLimits.LargeResultBytes, EveryWorkingPhase, []))
    {
    }

    /// <inheritdoc />
    public override string? Check(JsonElement arguments) =>
        Text(arguments, "server") is { } server && !McpNames.IsServerName(server)
            ? "$/server: a server's name is a lower-case letter, then up to 31 lower-case letters, digits, _ or -"
            : Text(arguments, "arguments") is { } given && !IsObject(given) ? "$/arguments: give the tool's arguments as one JSON object, for example {\"text\":\"hi\"}" : null;

    /// <summary>Whether <paramref name="text"/> is one JSON object.</summary>
    internal static bool IsObject(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview) =>
    [
        new("Server", Text(arguments, "server") ?? string.Empty),
        new("Tool", Text(arguments, "tool") ?? string.Empty),
        new("Arguments", Text(arguments, "arguments") ?? "{}"),
    ];

    /// <inheritdoc />
    public override string Render(ToolReceipt receipt) => TextOf(receipt);

    /// <summary>A server's error comes with the text it answered (plan revision 112, C11); a failure with no answer adds nothing.</summary>
    public override string RenderFailureDetail(ToolReceipt receipt) => FailureTextOf(receipt);

    /// <summary>The text a Kernel tool's failed receipt holds, the answer of the service it reached; empty when it holds none.</summary>
    internal static string FailureTextOf(ToolReceipt receipt) =>
        receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("text", out JsonElement text) && text.ValueKind == JsonValueKind.String ? text.GetString()! : string.Empty;

    /// <summary>The text a Kernel MCP tool's receipt holds for the model, or the receipt's data when it holds none.</summary>
    internal static string TextOf(ToolReceipt receipt) =>
        receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("text", out JsonElement text) && text.ValueKind == JsonValueKind.String
            ? text.GetString()!
            : receipt.Data.GetRawText();
}
