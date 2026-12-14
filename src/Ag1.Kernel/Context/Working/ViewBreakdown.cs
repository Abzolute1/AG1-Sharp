using Ag1.Contracts.Events;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Context.Working;

/// <summary>
/// What one request holds, by kind (context pass 2B), for the context panel: the seven kinds add up exactly to the figure the request gate
/// decided by. The fixed cost is estimated as one figure for the head and the tail together, so it is shared out among its parts by their
/// size; the history is counted message by message; and the provider's correction of the estimate, or a server's exact count, is shared out
/// among all seven in proportion. Every share is a whole number of tokens, by largest remainder, so nothing is lost to rounding.
/// </summary>
internal static class ViewBreakdown
{
    /// <summary>The breakdown of a compile.</summary>
    /// <param name="fixedUnits">
    /// The sizes, in UTF-16 units, of the system prompt, the harness's tools, the MCP tools, the memory and the rest of the state, and of
    /// the project's instructions as a sixth when the request has them (2026-12-10).
    /// </param>
    /// <param name="stats">What the compile reported.</param>
    /// <param name="total">The figure the gate decides by.</param>
    /// <param name="memory">The working memory: the window.</param>
    /// <param name="reserved">What the request keeps for its answer: the output limit it is sent with (row D-P8-95).</param>
    public static ViewReport Of(long[] fixedUnits, CompileStats stats, long total, WorkingMemory memory, int reserved)
    {
        ArgumentNullException.ThrowIfNull(fixedUnits);
        long[] fixedParts = Apportion(stats.FixedTokens, fixedUnits);
        long results = stats.ResultTokens;
        long messages = Math.Max(0, stats.TokensAfter - results);
        long[] parts = Apportion(Math.Max(0, total), [.. fixedParts.Take(5), messages, results, .. fixedParts.Skip(5)]);
        return new ViewReport(parts[0], parts[1], parts[2], parts[3], parts[4], parts[5], parts[6], Math.Max(0, total), memory.Window, reserved, stats.OutsideView, stats.Retrievable, parts.Length > 7 ? parts[7] : null);
    }

    /// <summary>The same breakdown brought to another total: a server's exact count in place of the estimate.</summary>
    public static ViewReport Rescale(ViewReport view, long total)
    {
        ArgumentNullException.ThrowIfNull(view);
        long[] kinds = [view.SystemPrompt, view.Tools, view.McpTools, view.Memory, view.WorkingState, view.Messages, view.ToolResults];
        long[] parts = Apportion(Math.Max(0, total), view.Instructions is { } instructions ? [.. kinds, instructions] : kinds);
        return view with
        {
            SystemPrompt = parts[0],
            Tools = parts[1],
            McpTools = parts[2],
            Memory = parts[3],
            WorkingState = parts[4],
            Messages = parts[5],
            ToolResults = parts[6],
            Total = Math.Max(0, total),
            Instructions = view.Instructions is null ? null : parts[7],
        };
    }

    /// <summary>
    /// <paramref name="total"/> shared out in proportion to <paramref name="weights"/>, in whole numbers that add up to it exactly: each gets
    /// the floor of its share, and what is left goes one by one to the largest remainders, the earlier first. With no weight at all, the
    /// last part takes everything.
    /// </summary>
    public static long[] Apportion(long total, long[] weights)
    {
        long[] parts = new long[weights.Length];
        Int128 sum = 0;
        foreach (long weight in weights)
        {
            sum += Math.Max(0, weight);
        }

        if (sum == 0)
        {
            parts[^1] = total;
            return parts;
        }

        var remainders = new (Int128 Remainder, int Index)[weights.Length];
        long given = 0;
        for (int index = 0; index < weights.Length; index++)
        {
            Int128 share = (Int128)total * Math.Max(0, weights[index]);
            parts[index] = (long)(share / sum);
            given += parts[index];
            remainders[index] = (share % sum, index);
        }

        foreach ((Int128 _, int index) in remainders.OrderByDescending(static pair => pair.Remainder).ThenBy(static pair => pair.Index).Take((int)(total - given)))
        {
            parts[index]++;
        }

        return parts;
    }
}
