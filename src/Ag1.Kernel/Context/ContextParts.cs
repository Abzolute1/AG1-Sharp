using System.Text;
using Ag1.Contracts.Model;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Context;

/// <summary>
/// The sizes, in UTF-16 units, of the parts of a request's fixed cost (context pass 2B): the system prompt, the harness's own tool
/// definitions, the definitions of the tools that reach MCP servers, and of the tail, the memory and earlier episodes apart from the rest
/// of the harness state; then the project's instructions, when the session has them (2026-12-10). The context panel shows the fixed cost
/// shared out among them in proportion.
/// </summary>
internal static class ContextParts
{
    /// <summary>
    /// The system prompt's, the harness tools' and the MCP tools' sizes, and the framed instructions' after them when there are any
    /// (<paramref name="instructionUnits"/> above 0).
    /// </summary>
    public static long[] Head(IReadOnlyList<ToolDefinition> tools, byte[] encodedTools, int instructionUnits = 0)
    {
        ToolDefinition[] mcp = [.. tools.Where(static tool => tool.Name is KernelTools.McpSearch or KernelTools.McpCall)];
        long all = Encoding.UTF8.GetCharCount(encodedTools);
        long reaching = mcp.Length == 0 ? 0 : Math.Min(all, Encoding.UTF8.GetCharCount(ModelCodec.EncodeTools(mcp)));
        return instructionUnits > 0 ? [SystemPrompt.Text.Length, all - reaching, reaching, instructionUnits] : [SystemPrompt.Text.Length, all - reaching, reaching];
    }

    /// <summary>
    /// The five parts of the fixed cost of a request whose tail, <paramref name="tailUnits"/> long as sent, says <paramref name="tail"/>, and
    /// the instructions as a sixth when the head has them. A tail sent as what changed, <paramref name="tailUnits"/> of its
    /// <paramref name="wholeUnits"/>, gives the memory its share of what is sent.
    /// </summary>
    public static long[] Fixed(long[] head, ContextTail tail, int tailUnits, int? wholeUnits = null)
    {
        long memory = wholeUnits is > 0 and var whole && whole != tailUnits ? (long)tail.MemoryUnits() * tailUnits / whole : tail.MemoryUnits();
        memory = Math.Clamp(memory, 0, tailUnits);
        return head.Length > 3 ? [head[0], head[1], head[2], memory, tailUnits - memory, head[3]] : [head[0], head[1], head[2], memory, tailUnits - memory];
    }
}
