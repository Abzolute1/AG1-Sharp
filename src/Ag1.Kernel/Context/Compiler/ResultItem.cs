using Ag1.Contracts.Model;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>The result of one tool call.</summary>
/// <param name="Seq">The message's position in the conversation.</param>
/// <param name="Message">The result as it was written: its text inside the envelope it was first shown in.</param>
/// <param name="Tool">The tool that produced it.</param>
/// <param name="OperationId">The operation that produced it, when there was one.</param>
/// <param name="ContentBytes">The UTF-8 size of the result's text before its envelope: what the thresholds of R1 are measured in.</param>
/// <param name="BudgetBytes">The most bytes of this tool's result that stay in view; above it the result is stored wherever it stands.</param>
/// <param name="Stored">The artifact that holds the result's text; null when there is none, and then the result is never reduced.</param>
/// <param name="Leased">Whether a lease pins the result in view.</param>
internal sealed record ResultItem(
    long Seq,
    ToolResultMessage Message,
    string Tool,
    OperationId? OperationId,
    int ContentBytes,
    int BudgetBytes,
    StubSource? Stored = null,
    bool Leased = false) : BranchItem(Seq)
{
    /// <inheritdoc />
    public override ModelMessage Written => Message;

    /// <summary>The model's id of the call this answers.</summary>
    public string CallId => Message.ToolCallId;

    /// <summary>Whether the call failed.</summary>
    public bool IsError => Message.IsError;

    /// <summary>Whether the result is shaped when it arrives: large enough for its tool's threshold (context pass 2B).</summary>
    /// <remarks>
    /// A command's result of more than <see cref="ArrivalRule.MostLines"/> lines is shaped too. A result that already shows a kept output
    /// in that shape is not shaped again (2026-12-11).
    /// </remarks>
    public bool Shaped
    {
        get
        {
            // A result of no more bytes than the most lines cannot have more lines: most results are decided without their text.
            bool large = ArrivalRule.Shapes(Tool, ContentBytes);
            if (!ShapedText.Command(Tool) || (!large && ContentBytes <= ArrivalRule.MostLines))
            {
                return large;
            }

            string inner = EnvelopeText.Inner(Message.Content) ?? string.Empty;
            return (large || ArrivalRule.ShapesLines(Tool, inner)) && !Execution.KeptOutput.Shows(inner);
        }
    }
}
