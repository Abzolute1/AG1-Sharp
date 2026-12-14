using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// The catalog of the build with one tool more: a fetch tool in tier T3 with an egress path, of the shape plan
/// §7.6 gives such a tool ("for a fetch tool: the URL's origin"). No shipped catalog has it; it lets the kernel's
/// side of Host-mediated egress be exercised with the deterministic doubles.
/// </summary>
internal sealed class EgressCatalog(IToolCatalog inner) : IToolCatalog
{
    /// <summary>The added tool's name.</summary>
    public const string Fetch = "egress_probe";

    private static readonly ToolCatalogEntry Entry = new(
        Fetch,
        "Fetch a URL through the Host.",
        Schema("""{"type":"object","additionalProperties":false,"required":["url"],"properties":{"url":{"type":"string","minLength":1}}}"""),
        ToolEffect.Network,
        ContainmentTier.WriteNet,
        MutatesWorkspace: false,
        DurableState.None,
        Egress: true,
        ResultBudgetBytes: 8 * 1024,
        TimeoutMsDefault: 30_000,
        TimeoutMsMax: 120_000,
        [GoalPhase.Planning, GoalPhase.Executing, GoalPhase.Verifying],
        []);

    public IReadOnlyList<ToolCatalogEntry> Entries { get; } = [.. inner.Entries, Entry];

    public bool TryPrepare(string tool, JsonElement arguments, [NotNullWhen(true)] out PreparedToolCall? call, [NotNullWhen(false)] out ToolFailure? failure)
    {
        if (!string.Equals(tool, Fetch, StringComparison.Ordinal))
        {
            return inner.TryPrepare(tool, arguments, out call, out failure);
        }

        failure = null;
        string? url = arguments.TryGetProperty("url", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        IReadOnlyList<string> origins = EgressDestination.OriginOf(url) is { } origin ? [origin] : [];
        call = new PreparedToolCall(Entry, CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments.GetRawText())), null, Entry.TimeoutMsDefault, new Dictionary<string, string>(StringComparer.Ordinal), origins);
        return true;
    }

    public Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment) =>
        string.Equals(call.Entry.Name, Fetch, StringComparison.Ordinal) ? null : inner.CommandDigest(call, environment);

    public IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview)
    {
        if (!string.Equals(call.Entry.Name, Fetch, StringComparison.Ordinal))
        {
            return inner.Describe(call, environment, preview);
        }

        using JsonDocument arguments = JsonDocument.Parse(call.ArgsCanonical);
        return [new ApprovalField("URL", arguments.RootElement.GetProperty("url").GetString()!)];
    }

    public string Render(ToolReceipt receipt, Sha256Digest resultDigest) => inner.Render(receipt, resultDigest);

    public ResultSource? SourceOf(ToolReceipt receipt) => inner.SourceOf(receipt);

    private static JsonElement Schema(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
