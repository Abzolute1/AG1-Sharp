using System.Globalization;
using Ag1.Contracts;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Kernel.Context;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Turns;

/// <summary>
/// What a turn makes of the tool calls of one answer (design spec P3.4 contract 6; audit 2026-12-02 G5, K8): every complete call
/// runs, whatever the answer stopped for, unless it was a refusal; a call the answer was cut off inside at its output limit is not
/// run, and the model is told how to make the change in parts; and a turn that keeps being cut off inside its calls ends rather
/// than loop.
/// </summary>
internal static class AnswerCalls
{
    /// <summary>How many answers in a row may be cut off inside a call before the turn ends at the output limit.</summary>
    public const int MostCutOffsInARow = 3;

    private const int MaxSummaryChars = 200;

    private static readonly string[] SummaryLabels = ["command", "path", "pattern", "glob"];

    /// <summary>Whether the calls of <paramref name="response"/> run: of every answer but a refusal.</summary>
    public static bool Run(ModelResponse response) => response.Stop != StopReason.Refusal;

    /// <summary>
    /// The call <paramref name="response"/> was cut off inside: its last block, when it stopped at its output limit there. Its
    /// arguments may be complete in form and yet not be what the model meant to send, so it is never run.
    /// </summary>
    public static ToolCallBlock? CutOff(ModelResponse response) =>
        response.Stop == StopReason.MaxTokens && response.Message.Blocks.Count > 0 && response.Message.Blocks[^1] is ToolCallBlock call ? call : null;

    /// <summary>What the model is told of the call it was cut off inside: that it did not run, and how to write the change in parts.</summary>
    public static ToolResult CutOffResult(ToolCallBlock call, int limit)
    {
        ErrorCode code = ErrorCodes.ToolCallCutOff;
        string message = string.Create(CultureInfo.InvariantCulture, $"Your answer reached its output limit of {limit} tokens while this {call.Name} call was being written, so the call was cut off and not run.")
            // Said in characters too, and with thinking counted (the live campaign of 2026-12-04): the model planned one large file.
            + string.Create(CultureInfo.InvariantCulture, $" Make the change in smaller parts: one answer holds about {limit * 3:N0} characters, thinking included. Split the code into several smaller files, one per answer, or write a short first part and add the rest with edit calls.");
        return new ToolResult(Envelope.HarnessSource, null, $"error: {code.Class} ({code.Value}): {message}\n", IsError: true);
    }

    /// <summary>
    /// How a turn goes on after an answer whose calls have their results: null to ask the model again, or the outcome it ends with.
    /// An answer with calls is always followed by another request, so the model sees their results, unless it was a refusal or the
    /// answers keep being cut off inside a call.
    /// </summary>
    public static Contracts.Events.TurnOutcome? After(ModelResponse response, int cutOffsInARow) => response.Stop switch
    {
        StopReason.Refusal => Contracts.Events.TurnOutcome.Refusal,
        StopReason.PauseTurn => null,
        _ when !response.ToolCalls.Any() => response.Stop == StopReason.MaxTokens ? Contracts.Events.TurnOutcome.MaxTokens : Contracts.Events.TurnOutcome.EndTurn,
        _ => cutOffsInARow >= MostCutOffsInARow ? Contracts.Events.TurnOutcome.MaxTokens : null,
    };

    /// <summary>
    /// What a shell call says it is for (2026-12-03): its <c>description</c> argument as one line, cut at the length of a summary; null
    /// when it gives none. Text from the model, shown to the owner beside the command and never in place of it in a question.
    /// </summary>
    [DisplayOnly]
    public static string? Purpose(ToolCallBlock call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (!string.Equals(call.Name, "shell", StringComparison.Ordinal) || call.Arguments is not { ValueKind: System.Text.Json.JsonValueKind.Object } arguments
            || !arguments.TryGetProperty("description", out System.Text.Json.JsonElement value) || value.ValueKind != System.Text.Json.JsonValueKind.String)
        {
            return null;
        }

        string line = new string([.. value.GetString()!.Select(static character => char.IsControl(character) ? ' ' : character)]).Trim();
        return line.Length == 0 ? null : line.Length <= MaxSummaryChars ? line : line[..MaxSummaryChars];
    }

    /// <summary>The one argument of a call that an onlooker most wants to see: the command, the path or the pattern.</summary>
    [DisplayOnly]
    public static string Summarise(IToolCatalog catalog, ToolHostEnvironment environment, ToolCallBlock call)
    {
        if (!catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _))
        {
            return string.Empty;
        }

        IReadOnlyList<ApprovalField> fields = catalog.Describe(prepared, environment, preview: null);
        ApprovalField? telling = SummaryLabels.Select(label => fields.FirstOrDefault(field => string.Equals(field.Label, label, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(static field => field is not null);
        string value = (telling ?? (fields.Count > 0 ? fields[0] : null))?.Value ?? string.Empty;
        return value.Length <= MaxSummaryChars ? value : value[..MaxSummaryChars];
    }
}
