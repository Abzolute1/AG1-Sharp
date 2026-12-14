using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Policy;
using Ag1.Tools.Catalog;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// A write or edit of the verifier configuration is durable state of the workspace (SI-07, rule F-4; plan revision 118,
/// design notes C17), so a tainted session is asked first; every other path is none, as before.
/// </summary>
public sealed class VerifierConfigStateTests
{
    private const string Hash = "0000000000000000000000000000000000000000000000000000000000000000";

    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    [Theory]
    [InlineData(".ag1s/verify.json", DurableState.Workspace)]
    [InlineData(".ag1s\\verify.json", DurableState.Workspace)]
    [InlineData(".AG1S/Verify.JSON", DurableState.Workspace)]
    [InlineData("verify.json", DurableState.None)]
    [InlineData(".ag1s/ignore", DurableState.None)]
    [InlineData(".ag1s/verify.json.bak", DurableState.None)]
    [InlineData("src/.ag1s/verify.json", DurableState.None)]
    [InlineData("src/Calc.cs", DurableState.None)]
    public void A_write_and_an_edit_of_the_verifier_configuration_are_the_workspaces_durable_state(string path, DurableState expected)
    {
        string escaped = JsonEncodedText.Encode(path).ToString();
        Assert.True(Catalog.TryPrepare("write", Json("{\"path\":\"" + escaped + "\",\"content\":\"x\",\"expectedSha256\":\"absent\"}"), out PreparedToolCall? write, out _));
        Assert.True(Catalog.TryPrepare("edit", Json("{\"path\":\"" + escaped + "\",\"expectedSha256\":\"" + Hash + "\",\"edits\":[{\"oldText\":\"a\",\"newText\":\"b\"}]}"), out PreparedToolCall? edit, out _));

        Assert.Equal((expected, expected), (write.DurableState, edit.DurableState));
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
