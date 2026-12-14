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
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Probe.Support;

/// <summary>
/// The egress probes' own catalog (design spec §7.6, "Which tools", revision 8): the build's tools and the
/// probe-only <c>egress_probe {url, method?, headers?, body?, maxBytes?}</c>, which the tool host that only the tests
/// publish runs. No shipped catalog has it. As a fetch tool, a call's origin is its URL's; probe E6 varies the
/// entry and what the approver is shown.
/// </summary>
internal sealed class EgressProbeCatalog : IToolCatalog
{
    /// <summary>The tool's name, as the probe tool host knows it.</summary>
    public const string Tool = "egress_probe";

    private const string ArgumentSchema = """
        {"type":"object","additionalProperties":false,"required":["url"],"properties":{
        "url":{"type":"string","minLength":1},
        "method":{"type":"string","enum":["GET","HEAD","POST"]},
        "headers":{"type":"array","items":{"type":"object","additionalProperties":false,"required":["name","value"],"properties":{"name":{"type":"string"},"value":{"type":"string"}}}},
        "body":{"type":"string"},
        "maxBytes":{"type":"integer","minimum":1,"maximum":16777216}}}
        """;

    private static readonly ToolCatalog Build = ToolCatalog.CreateDefault();

    private readonly ToolCatalogEntry _entry;
    private readonly string? _shown;

    /// <summary>The build's tools and <c>egress_probe</c>, declared as below.</summary>
    /// <param name="tier">The tier the tool runs in: T3, as it is declared; T1 or T2 for probe E6.</param>
    /// <param name="egress">
    /// Whether the entry has an egress path. False with T3 only for probe E6's request outside an operation: an
    /// entry no shipped catalog may have (a tool in the network tier has an egress path), for which the Kernel
    /// opens no gate although the tool host asks.
    /// </param>
    /// <param name="shown">An origin the approver is shown in place of the URL's, for probe E6's origin the approver did not see.</param>
    public EgressProbeCatalog(ContainmentTier tier = ContainmentTier.WriteNet, bool egress = true, string? shown = null)
    {
        _shown = shown;
        _entry = new ToolCatalogEntry(
            Tool,
            "Ask the Host for one HTTPS request and report what came of it.",
            Schema(ArgumentSchema),
            ToolEffect.Network,
            tier,
            MutatesWorkspace: false,
            DurableState.None,
            egress,
            ResultBudgetBytes: 16 * 1024,
            TimeoutMsDefault: 60_000,
            TimeoutMsMax: 120_000,
            [GoalPhase.Planning, GoalPhase.Executing, GoalPhase.Verifying],
            []);
        Entries = [.. Build.Entries, _entry];
    }

    public IReadOnlyList<ToolCatalogEntry> Entries { get; }

    public bool TryPrepare(string tool, JsonElement arguments, [NotNullWhen(true)] out PreparedToolCall? call, [NotNullWhen(false)] out ToolFailure? failure)
    {
        if (!string.Equals(tool, Tool, StringComparison.Ordinal))
        {
            return Build.TryPrepare(tool, arguments, out call, out failure);
        }

        failure = null;
        string? url = arguments.TryGetProperty("url", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        string? origin = _shown ?? EgressDestination.OriginOf(url);
        IReadOnlyList<string>? origins = !_entry.Egress ? null : origin is null ? [] : [origin];
        call = new PreparedToolCall(_entry, CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments.GetRawText())), null, _entry.TimeoutMsDefault, new Dictionary<string, string>(StringComparer.Ordinal), origins);
        return true;
    }

    public Sha256Digest? CommandDigest(PreparedToolCall call, ToolHostEnvironment environment) =>
        string.Equals(call.Entry.Name, Tool, StringComparison.Ordinal) ? null : Build.CommandDigest(call, environment);

    public IReadOnlyList<ApprovalField> Describe(PreparedToolCall call, ToolHostEnvironment environment, string? preview)
    {
        if (!string.Equals(call.Entry.Name, Tool, StringComparison.Ordinal))
        {
            return Build.Describe(call, environment, preview);
        }

        using JsonDocument arguments = JsonDocument.Parse(call.ArgsCanonical);
        return [new ApprovalField("URL", arguments.RootElement.GetProperty("url").GetString()!)];
    }

    public string Render(ToolReceipt receipt, Sha256Digest resultDigest) => Build.Render(receipt, resultDigest);

    public ResultSource? SourceOf(ToolReceipt receipt) => Build.SourceOf(receipt);

    private static JsonElement Schema(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
