using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Tools.Catalog;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// <c>source_context</c>'s catalogue entry (design spec P4.4 contract 7; plan revision 38, S5): a read in tier T1 that
/// changes nothing; its arguments refused before any operation exists when a path is not a workspace path or a range
/// runs backwards; a capsule shown as each excerpt after one line naming its file, lines and status.
/// </summary>
public sealed class SourceContextSpecTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    [Fact]
    public void A_capsule_is_a_read_in_the_read_only_tier_that_outlives_nothing()
    {
        ToolCatalogEntry entry = Catalog.Entries.Single(static entry => string.Equals(entry.Name, "source_context", StringComparison.Ordinal));
        Assert.Equal((ToolEffect.Read, Domain.Containment.ContainmentTier.ReadOnly, false, DurableState.None, false), (entry.Effect, entry.MinTier, entry.MutatesWorkspace, entry.DurableState, entry.Egress));
        Assert.True(Catalog.TryPrepare("source_context", Json("""{"excerpts":[{"path":"src/a.cs","start":1,"end":3}],"maxChars":5000}"""), out _, out _));
    }

    [Theory]
    [InlineData("""{"excerpts":[{"path":"../outside.txt","start":1,"end":1}]}""", "$/excerpts/0/path: the path is refused")]
    [InlineData("""{"excerpts":[{"path":"a.txt","start":1,"end":1},{"path":"b.txt","start":5,"end":4}]}""", "$/excerpts/1: end is before start")]
    public void A_path_outside_the_workspace_or_a_backward_range_is_refused(string arguments, string problem)
    {
        Assert.False(Catalog.TryPrepare("source_context", Json(arguments), out _, out ToolFailure? failure));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, failure.Code);
        Assert.Contains(problem, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"excerpts":[]}""")]
    [InlineData("""{"excerpts":[{"path":"a","start":0,"end":1}]}""")]
    [InlineData("""{"excerpts":[{"path":"a","start":1}]}""")]
    [InlineData("""{"excerpts":[{"path":"a","start":1,"end":1,"lines":"1-1"}]}""")]
    public void A_capsule_its_schema_refuses_is_refused(string arguments)
    {
        Assert.False(Catalog.TryPrepare("source_context", Json(arguments), out _, out ToolFailure? failure));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, failure.Code);
    }

    [Fact]
    public void A_capsule_is_shown_excerpt_by_excerpt_after_a_line_naming_each()
    {
        var receipt = new ToolReceipt("source_context", EffectCertainty.None, null, null, [], Json("""
            {"excerpts":[
              {"path":"a.txt","status":"current","file":"file:a.txt@sha256:ab","lines":"3-4","text":"three\nfour","truncated":true},
              {"path":"gone.txt","status":"missing","file":null,"lines":null,"text":"","truncated":false}],"chars":10}
            """));

        Assert.Equal("file:a.txt@sha256:ab lines 3-4 (current, cut to fit)\nthree\nfour\ngone.txt (missing)\n", new SourceContextSpec().Render(receipt));
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
