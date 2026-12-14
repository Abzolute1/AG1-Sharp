using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;

namespace Ag1.Kernel.Execution;

/// <summary>
/// What a turn that runs to a structure of its own says of each of the model's calls before it runs (parallel subagents of
/// 2026-12-03): an Ultra turn refuses a call its current step does not take, and names the part a <c>task</c> call's child plays.
/// </summary>
internal interface ICallGate
{
    /// <summary>Why <paramref name="call"/> does not run now, in words for the model; null when it runs.</summary>
    ToolException? Refusal(ToolCallBlock call, PreparedToolCall prepared);

    /// <summary>The part the child of the <c>task</c> call <paramref name="call"/> plays; null for none.</summary>
    Subagents.ChildOrder? OrderFor(ToolCallBlock call);
}
