using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Tools.Catalog;
using Ag1.Tools.Schema;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>design spec AC-3.11: every tool has every field of §7.6, and a tool without an effect cannot be registered.</summary>
public sealed class CompletenessTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    private static readonly string[] Fields =
    [
        "name", "description", "inputSchema", "effect", "minTier", "mutatesWorkspace", "durableState", "egress",
        "resultBudgetBytes", "timeoutMsDefault", "timeoutMsMax", "phases", "ruleArguments",
    ];

    [Fact]
    public void The_catalog_holds_the_twenty_eight_tools_with_the_effect_tier_and_budget_the_contracts_give_them()
    {
        (string, ToolEffect, ContainmentTier, bool, int)[] expected =
        [
            ("read", ToolEffect.Read, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("ls", ToolEffect.Read, ContainmentTier.ReadOnly, false, 24 * 1024),
            ("grep", ToolEffect.Read, ContainmentTier.ReadOnly, false, 24 * 1024),
            ("find", ToolEffect.Read, ContainmentTier.ReadOnly, false, 24 * 1024),
            ("write", ToolEffect.WriteWorkspace, ContainmentTier.Write, true, 8 * 1024),
            ("edit", ToolEffect.WriteWorkspace, ContainmentTier.Write, true, 56 * 1024),
            ("shell", ToolEffect.Execute, ContainmentTier.ReadOnly, true, 24 * 1024),
            ("task_state", ToolEffect.StateOnly, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("todo", ToolEffect.StateOnly, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("artifact", ToolEffect.StateOnly, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("memory", ToolEffect.StateOnly, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("episode", ToolEffect.StateOnly, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("source_context", ToolEffect.Read, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("repo", ToolEffect.Read, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("job", ToolEffect.Execute, ContainmentTier.Write, true, 24 * 1024),
            ("task", ToolEffect.StateOnly, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("check", ToolEffect.Execute, ContainmentTier.Write, true, 56 * 1024),
            ("submit_plan", ToolEffect.StateOnly, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("complete", ToolEffect.StateOnly, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("submit_summary", ToolEffect.StateOnly, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("web_search", ToolEffect.Network, ContainmentTier.WriteNet, false, 24 * 1024),
            ("web_fetch", ToolEffect.Network, ContainmentTier.WriteNet, false, 24 * 1024),
            ("web_download", ToolEffect.Network, ContainmentTier.WriteNet, true, 8 * 1024),
            ("mcp_search", ToolEffect.Read, ContainmentTier.ReadOnly, false, 64 * 1024),
            ("mcp_call", ToolEffect.Execute, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("github", ToolEffect.Network, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("preview", ToolEffect.Read, ContainmentTier.ReadOnly, false, 56 * 1024),
            ("mockup", ToolEffect.Read, ContainmentTier.ReadOnly, false, 8 * 1024),
        ];

        Assert.Equal(expected, Catalog.Entries.Select(static entry => (entry.Name, entry.Effect, entry.MinTier, entry.MutatesWorkspace, entry.ResultBudgetBytes)));
        // Every tool has shell's time limits but check, which has a verifier's (plan revision 40, C3), and the web tools, which
        // have a page's and the only egress paths (plan revision 76, C21), and github, which has a request's and the Host's egress
        // (plan revision 114, C13).
        Assert.All(Catalog.Entries.Where(static entry => entry.Name is not ("check" or "web_search" or "web_fetch" or "web_download" or "github")), static entry => Assert.Equal((120_000, 600_000, false), (entry.TimeoutMsDefault, entry.TimeoutMsMax, entry.Egress)));
        ToolCatalogEntry check = Catalog.Entries.Single(static entry => entry.Name is "check");
        Assert.Equal((300_000, 1_800_000, false), (check.TimeoutMsDefault, check.TimeoutMsMax, check.Egress));
        ToolCatalogEntry search = Catalog.Entries.Single(static entry => entry.Name is "web_search");
        Assert.Equal((45_000, 60_000, true), (search.TimeoutMsDefault, search.TimeoutMsMax, search.Egress));

        // web_fetch: contract 6's 30 s in total, which no call raises (plan revision 120, C19).
        ToolCatalogEntry fetch = Catalog.Entries.Single(static entry => entry.Name is "web_fetch");
        Assert.Equal((30_000, 30_000, true), (fetch.TimeoutMsDefault, fetch.TimeoutMsMax, fetch.Egress));
        ToolCatalogEntry download = Catalog.Entries.Single(static entry => entry.Name is "web_download");
        Assert.Equal((60_000, 60_000, true), (download.TimeoutMsDefault, download.TimeoutMsMax, download.Egress));
        ToolCatalogEntry github = Catalog.Entries.Single(static entry => entry.Name is "github");
        Assert.Equal((120_000, 900_000, true), (github.TimeoutMsDefault, github.TimeoutMsMax, github.Egress));
        Assert.Equal(["action"], github.RuleArguments);

        // The P3 tools change no durable state; the Kernel tools of P4 step 2 change the session's (plan revision 36); the web
        // tools of plan revision 76 change none, the MCP tools of plan revision 112 none of their own, and github none here, and preview none (plan revision 167), and mockup none of the session's: its mockups are the Host's (2026-12-10).
        Assert.Equal(
            [DurableState.None, DurableState.None, DurableState.None, DurableState.None, DurableState.None, DurableState.None, DurableState.None, DurableState.Session, DurableState.Session, DurableState.Session, DurableState.Workspace, DurableState.Workspace, DurableState.None, DurableState.None, DurableState.None, DurableState.Session, DurableState.None, DurableState.Session, DurableState.Session, DurableState.Session, DurableState.None, DurableState.None, DurableState.None, DurableState.None, DurableState.None, DurableState.None, DurableState.None, DurableState.None],
            Catalog.Entries.Select(static entry => entry.DurableState));
    }

    [Fact]
    public void Every_tool_is_written_as_data_with_every_field_of_the_policy_contract()
    {
        using JsonDocument catalog = JsonDocument.Parse(ToolCatalogCodec.Encode(Catalog.Entries));

        Assert.Equal(28, catalog.RootElement.GetArrayLength());
        foreach (JsonElement entry in catalog.RootElement.EnumerateArray())
        {
            Assert.Equal(Fields, entry.EnumerateObject().Select(static member => member.Name), StringComparer.Ordinal);
            Assert.All(entry.EnumerateObject(), static member => Assert.NotEqual(JsonValueKind.Null, member.Value.ValueKind));
            Assert.Equal(JsonValueKind.Object, entry.GetProperty("inputSchema").ValueKind);
            Assert.NotEqual("None", entry.GetProperty("effect").GetString(), StringComparer.Ordinal);
            Assert.NotEqual("None", entry.GetProperty("minTier").GetString(), StringComparer.Ordinal);
            Assert.NotEmpty(entry.GetProperty("phases").EnumerateArray());
            Assert.NotEmpty(entry.GetProperty("description").GetString()!);
        }
    }

    [Fact]
    public void Every_schema_is_a_closed_object_and_no_rule_argument_is_free_text()
    {
        string[] freeText = ["command", "content", "pattern", "oldText", "newText", "edits"];

        foreach (ToolCatalogEntry entry in Catalog.Entries)
        {
            JsonSchema schema = JsonSchema.Compile(entry.InputSchema);

            Assert.Equal("object", entry.InputSchema.GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.False, entry.InputSchema.GetProperty("additionalProperties").ValueKind);
            Assert.DoesNotContain("preview", schema.PropertyNames, StringComparer.Ordinal);
            Assert.All(entry.RuleArguments, argument => Assert.Contains(argument, schema.PropertyNames, StringComparer.Ordinal));
            Assert.All(entry.RuleArguments, argument => Assert.DoesNotContain(argument, freeText, StringComparer.Ordinal));
            Assert.Equal(entry.Name, entry.ToDefinition().Name);
        }
    }

    [Fact]
    public void The_tool_surface_has_one_digest_that_changes_with_what_the_model_is_told()
    {
        ToolCatalogEntry read = Catalog.Entries[0];

        Assert.Equal(
            ToolCatalogCodec.SurfaceDigest([.. Catalog.Entries.Select(static entry => entry.ToDefinition())]),
            ToolCatalogCodec.SurfaceDigest([.. ToolCatalog.CreateDefault().Entries.Select(static entry => entry.ToDefinition())]));
        Assert.NotEqual(
            ToolCatalogCodec.SurfaceDigest([read.ToDefinition()]),
            ToolCatalogCodec.SurfaceDigest([(read with { Description = read.Description + " " }).ToDefinition()]));
    }

    [Fact]
    public void A_tool_without_an_effect_cannot_be_registered()
    {
        ToolException error = Assert.Throws<ToolException>(() => ToolCatalog.Create([new TestSpec(Catalog.Entries[0] with { Effect = ToolEffect.None })]));

        Assert.Equal(ErrorCodes.ToolCatalogInvalid, error.Code);
        Assert.Contains("declares no effect", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_tool_that_leaves_another_field_unset_cannot_be_registered_either()
    {
        ToolCatalogEntry good = Catalog.Entries[0];
        ToolCatalogEntry[] bad =
        [
            good with { Name = string.Empty },
            good with { Name = "Read" },
            good with { Name = "9lives" },
            good with { Name = "read file" },
            good with { Description = " " },
            good with { Effect = (ToolEffect)99 },
            good with { MinTier = ContainmentTier.None },
            good with { MinTier = (ContainmentTier)9 },
            good with { DurableState = (DurableState)9 },
            good with { ResultBudgetBytes = 0 },
            good with { TimeoutMsDefault = 0 },
            good with { TimeoutMsDefault = 700_000 },
            good with { Phases = [] },
            good with { Phases = [GoalPhase.None] },
            good with { RuleArguments = ["nope"] },
        ];

        Assert.All(bad, static entry => Assert.Equal(ErrorCodes.ToolCatalogInvalid, Assert.Throws<ToolException>(() => ToolCatalog.Create([new TestSpec(entry)])).Code));
        Assert.Single(ToolCatalog.Create([new TestSpec(good)]).Entries);
    }

    [Fact]
    public void A_tool_whose_fields_contradict_each_other_cannot_be_registered()
    {
        ToolCatalogEntry read = Catalog.Entries[0];
        ToolCatalogEntry write = Catalog.Entries[4];
        ToolCatalogEntry[] bad =
        [
            read with { MutatesWorkspace = true },
            read with { Effect = ToolEffect.StateOnly, MutatesWorkspace = true },
            write with { MutatesWorkspace = false },
            write with { MinTier = ContainmentTier.ReadOnly },
            read with { Effect = ToolEffect.HostControl, MinTier = ContainmentTier.Write },
            read with { Effect = ToolEffect.Network, Egress = false },
            read with { MinTier = ContainmentTier.WriteNet, Egress = false },
        ];

        Assert.All(bad, static entry => Assert.Equal(ErrorCodes.ToolCatalogInvalid, Assert.Throws<ToolException>(() => ToolCatalog.Create([new TestSpec(entry)])).Code));
        Assert.Single(ToolCatalog.Create([new TestSpec(read with { Effect = ToolEffect.Network, Egress = true })]).Entries);
        Assert.Single(ToolCatalog.Create([new TestSpec(read with { Effect = ToolEffect.HostControl, MinTier = ContainmentTier.HostControl })]).Entries);
    }

    [Fact]
    public void Two_tools_cannot_share_a_name_and_a_schema_with_an_unenforced_keyword_is_refused()
    {
        ToolCatalogEntry read = Catalog.Entries[0];
        using JsonDocument open = JsonDocument.Parse("""{"type":"object","properties":{}}""");

        Assert.Equal(ErrorCodes.ToolCatalogInvalid, Assert.Throws<ToolException>(() => ToolCatalog.Create([new TestSpec(read), new TestSpec(read)])).Code);
        Assert.Equal(ErrorCodes.ToolCatalogInvalid, Assert.Throws<ToolException>(() => new TestSpec(read with { InputSchema = open.RootElement.Clone() })).Code);
    }
}
