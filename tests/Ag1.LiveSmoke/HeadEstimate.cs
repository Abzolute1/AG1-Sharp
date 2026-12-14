using System.Text;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context;
using Ag1.Tools.Catalog;

namespace Ag1.LiveSmoke;

/// <summary>
/// The size of the fixed head every request of the gate carries: the system prompt and the definitions of the tools a session with
/// no MCP server and no GitHub token is offered. The product's own estimate is a third of its characters; the budget's bound before
/// anything is counted is one token per byte.
/// </summary>
internal static class HeadEstimate
{
    private static readonly string[] Withheld = ["mcp_search", "mcp_call", "github", "preview", "mockup"];

    /// <summary>The head's characters, its UTF-8 bytes and the product's token estimate.</summary>
    public static (int Characters, int Bytes, int Tokens) Measure()
    {
        byte[] tools = ModelCodec.EncodeTools([.. ToolCatalog.CreateDefault().Entries.Where(static entry => !Withheld.Contains(entry.Name, StringComparer.Ordinal)).Select(static entry => entry.ToDefinition())]);
        int characters = SystemPrompt.Text.Length + Encoding.UTF8.GetCharCount(tools);
        int bytes = Encoding.UTF8.GetByteCount(SystemPrompt.Text) + tools.Length;
        return (characters, bytes, (characters + 2) / 3);
    }
}
