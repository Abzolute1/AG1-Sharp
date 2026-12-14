using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Execution;

/// <summary>What one tool run came to; the runner adds the output streams and makes the receipt.</summary>
/// <param name="Status">How it ended.</param>
/// <param name="Effect">Whether anything outside the tool host changed: <c>None</c> or <c>Committed</c>.</param>
/// <param name="Data">The tool's own result.</param>
/// <param name="Error">Why it failed; null when it did what was asked.</param>
/// <param name="Target">The file it changed or would change.</param>
/// <param name="ExitCode">The exit code of a command that ran to its end.</param>
internal sealed record ToolOutcome(
    ToolStatus Status,
    EffectCertainty Effect,
    JsonElement Data,
    ToolFailure? Error = null,
    TargetChange? Target = null,
    int? ExitCode = null)
{
    /// <summary>A tool that did what was asked and changed nothing.</summary>
    public static ToolOutcome Read<T>(T data)
        where T : class =>
        new(ToolStatus.Succeeded, EffectCertainty.None, ToolJson.WriteData(data));

    /// <summary>A tool that could not do what was asked and changed nothing.</summary>
    public static ToolOutcome Failed(ToolFailure error, TargetChange? target = null, JsonElement? data = null) =>
        new(ToolStatus.Failed, EffectCertainty.None, data ?? ToolJson.EmptyObject, error, target);
}
