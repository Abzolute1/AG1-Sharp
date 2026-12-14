using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Tools.Catalog;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// Design spec §7.6, "Authority": the catalog derives the origins a call may reach from its arguments, and a
/// prepared call carries them. A tool without an egress path carries none; one with an egress path that names
/// none carries an empty list, so that it can reach nothing.
/// </summary>
public sealed class OriginTests
{
    private static readonly ToolCatalogEntry Fetching = ToolCatalog.CreateDefault().Entries.Single(static entry => string.Equals(entry.Name, "read", StringComparison.Ordinal)) with
    {
        Name = "fetch_test",
        Effect = ToolEffect.Network,
        MinTier = ContainmentTier.WriteNet,
        Egress = true,
    };

    public static TheoryData<string, string> DefaultCalls => PrepareTests.ValidCalls;

    [Theory]
    [MemberData(nameof(DefaultCalls))]
    public void No_call_of_the_shipped_tools_reaches_an_origin(string tool, string arguments)
    {
        Assert.True(ToolCatalog.CreateDefault().TryPrepare(tool, Json(arguments), out PreparedToolCall? call, out ToolFailure? failure), failure?.Message);

        Assert.Null(call.Origins);
        Assert.False(call.Entry.Egress);
    }

    [Fact]
    public void A_tool_with_an_egress_path_carries_the_origins_its_spec_derives()
    {
        ToolCatalog catalog = ToolCatalog.Create([new OriginSpec(Fetching, static _ => ["https://example.com", "https://example.org"])]);

        Assert.True(catalog.TryPrepare("fetch_test", Json("""{"path":"a.txt"}"""), out PreparedToolCall? call, out ToolFailure? failure), failure?.Message);

        Assert.Equal(["https://example.com", "https://example.org"], call.Origins!, StringComparer.Ordinal);
    }

    [Fact]
    public void A_tool_with_an_egress_path_whose_spec_names_none_can_reach_nothing()
    {
        ToolCatalog catalog = ToolCatalog.Create([new OriginSpec(Fetching, static _ => null)]);

        Assert.True(catalog.TryPrepare("fetch_test", Json("""{"path":"a.txt"}"""), out PreparedToolCall? call, out _));

        Assert.NotNull(call.Origins);
        Assert.Empty(call.Origins);
    }

    [Fact]
    public void Origins_a_spec_derives_for_a_tool_without_an_egress_path_are_not_carried()
    {
        ToolCatalogEntry plain = Fetching with { Effect = ToolEffect.Read, MinTier = ContainmentTier.ReadOnly, Egress = false };
        ToolCatalog catalog = ToolCatalog.Create([new OriginSpec(plain, static _ => ["https://example.com"])]);

        Assert.True(catalog.TryPrepare("fetch_test", Json("""{"path":"a.txt"}"""), out PreparedToolCall? call, out _));

        Assert.Null(call.Origins);
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    /// <summary>A tool whose origins are whatever a test says.</summary>
    private sealed class OriginSpec(ToolCatalogEntry entry, Func<JsonElement, IReadOnlyList<string>?> origins) : ToolSpec(entry)
    {
        public override IReadOnlyList<string>? Origins(JsonElement arguments) => origins(arguments);

        public override string Render(ToolReceipt receipt) => "rendered";
    }
}
