using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Subagents;

namespace Ag1.Kernel.Turns;

/// <summary>
/// The calls of one answer, run and answered (design spec P3.4 contract 6; parallel subagents of 2026-12-03). Each call runs in
/// its order and gets its result, run or not, as before. Two or more <c>task</c> calls next to each other run as one parallel step
/// (<see cref="ParallelStep"/>) when the session's agents limit is above 1; their results are then given in call order once all
/// have ended. At a limit of 1 every call runs alone, exactly as before parallel steps. An Ultra turn's gate sees every call before
/// it runs, and the turn checks what was built before the model is asked again.
/// </summary>
internal sealed class AnswerRun(SessionRecord record, KernelOptions options, ContextAssembler assembler, ToolResultResolver results, ISessionObserver? observer, Func<TurnId, Task> recordPending)
{
    private bool _inspectionOnly = true;
    private int _emptyFollowUp;

    /// <summary>Whether a call of the turn has run.</summary>
    public bool RanCalls { get; private set; }

    /// <summary>How many consecutive replies ended inside a call, including the current reply.</summary>
    public int CutOffs { get; private set; }

    /// <summary>The output limit the request this answer came from was sent with (row D-P8-95); null for the session's own.</summary>
    private int? OutputLimit { get; set; }

    /// <summary>The turn's Ultra orchestration; null for an ordinary turn.</summary>
    public Ultra.UltraTurn? Ultra { get; set; }

    /// <summary>
    /// A local stream can finish after thinking without delivering an answer. Keep the recorded response and usage.
    /// Continue once through the budgeted request loop, never replay a call or resume after a possible side effect.
    /// GoalDriver owns all goal continuations and counts idle turns against its own limit.
    /// </summary>
    public bool ContinueEmptyReply(ModelResponse response, int number)
    {
        if (!response.EmptyEnd
            || options.Provider is not { Local: true, BaseUrl.IsLoopback: true, Protocol: Domain.Providers.ProviderProtocol.OpenAiCompat })
        {
            return false;
        }

        // An entirely empty stream before any work gives us no evidence of an interrupted answer.
        if (_emptyFollowUp != 0 || !_inspectionOnly
            || (!RanCalls && !response.Message.Blocks.OfType<ThinkingBlock>().Any(static block => !string.IsNullOrWhiteSpace(block.Text))))
        {
            throw new ProviderException(ErrorCodes.ProviderResponseMalformed,
                "The local model stopped without a visible reply. Review any tool results before continuing.");
        }

        _emptyFollowUp = number + 1;
        return true;
    }

    /// <summary>Ask for continuation on the one follow-up only, retaining any existing progress notes.</summary>
    public IReadOnlyList<string> Checkpoint(int number, IReadOnlyList<string> notes) =>
        number == _emptyFollowUp
            ? [.. notes, "Your last response ended without a visible reply. Continue from the results already here. Do not repeat actions. Give a visible answer or the next permitted tool call."]
            : notes;

    /// <summary>Runs the calls of <paramref name="response"/>, the answer to request <paramref name="number"/>, and adds each result.</summary>
    public async Task RunAsync(ExecutionScope scope, ToolCallRunner calls, OperationExecutor executor, ModelResponse response, int number, int? outputLimit, CancellationToken cancellationToken)
    {
        if (response.Stop == StopReason.ToolUse && !response.ToolCalls.Any())
        {
            throw new ProviderException(ErrorCodes.ProviderResponseMalformed, "The model's response stopped for a tool call and has none.");
        }

        calls.BeginAnswer();
        // Complete calls run whatever the answer stopped for, but a refusal; a call cut off at the output limit never runs (K8, G5).
        ToolCallBlock? cut = AnswerCalls.CutOff(response);
        CutOffs = cut is null ? 0 : CutOffs + 1;
        OutputLimit = outputLimit;
        // The calls run and are answered as they were recorded: their preconditions were filled once, before the answer was recorded.
        List<ToolCallBlock> all = [.. response.ToolCalls];
        bool runs = AnswerCalls.Run(response);
        IReadOnlyList<ToolCallBlock> keyed = [.. all.Select(call => Keyed(call, number))];
        if (runs)
        {
            Ultra?.Before(keyed);
        }
        for (int index = 0; index < all.Count;)
        {
            int step = StepAt(all, index, cut);
            if (runs && step >= 2 && options.AgentsInForce > 1 && !cancellationToken.IsCancellationRequested)
            {
                // Several subagents at once; each result is given in call order once all have ended (parallel subagents of 2026-12-03).
                foreach (ToolCallBlock call in all.Skip(index).Take(step))
                {
                    observer?.OnToolCall(record.SessionId, scope.TurnId, call.Name, AnswerCalls.Summarise(scope.Ports.Catalog, scope.Environment, call), AnswerCalls.Purpose(call));
                }

                RanCalls = true;
                await new ParallelStep(scope, calls.RunAsync, options.AgentsInForce).RunAsync([.. keyed.Skip(index).Take(step)], cancellationToken).ConfigureAwait(false);
                foreach (ToolCallBlock call in all.Skip(index).Take(step))
                {
                    await ResultAsync(scope, call, number, cutHere: false).ConfigureAwait(false);
                }

                index += step;
                continue;
            }

            ToolCallBlock one = all[index];
            bool cutHere = IsCut(one, cut);
            if (runs && !cutHere && !cancellationToken.IsCancellationRequested)
            {
                observer?.OnToolCall(record.SessionId, scope.TurnId, one.Name, AnswerCalls.Summarise(scope.Ports.Catalog, scope.Environment, one), AnswerCalls.Purpose(one));
                RanCalls = true;
                await RunCallAsync(calls, keyed[index], cancellationToken).ConfigureAwait(false);
            }

            await ResultAsync(scope, one, number, cutHere).ConfigureAwait(false);
            index++;
        }

        if (Ultra is { } ultra && runs && !cancellationToken.IsCancellationRequested)
        {
            await ultra.AfterAsync(executor, keyed, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The call as its operations are keyed: with the request that made it (audit 2026-12-02 K9). An unusable id is left to be refused.</summary>
    public static ToolCallBlock Keyed(ToolCallBlock call, int number) =>
        call.Id.Length is > 0 and <= ToolResultResolver.MaxCallIdLength ? call with { Id = ToolResultResolver.KeyCallId(call.Id, number) } : call;

    /// <summary>How many <c>task</c> calls stand together from <paramref name="index"/>, none of them the call the answer was cut off inside.</summary>
    private static int StepAt(List<ToolCallBlock> all, int index, ToolCallBlock? cut)
    {
        int end = index;
        while (end < all.Count && ParallelStep.Joins(all[end]) && !IsCut(all[end], cut))
        {
            end++;
        }

        return end - index;
    }

    /// <summary>The response reader names the cut call from the raw answer; normalised calls keep the same id.</summary>
    private static bool IsCut(ToolCallBlock call, ToolCallBlock? cut) =>
        cut is not null && string.Equals(call.Id, cut.Id, StringComparison.Ordinal);

    /// <summary>Every call of an answer gets its result, run or not: the next request shows the model what became of each.</summary>
    private async Task ResultAsync(ExecutionScope scope, ToolCallBlock call, int number, bool cutHere)
    {
        ToolResult result = cutHere ? AnswerCalls.CutOffResult(call, OutputLimit ?? options.MaxOutputTokens) : await results.ResolveAsync(scope.TurnId, call, number, CancellationToken.None).ConfigureAwait(false);
        _inspectionOnly &= !result.IsError && call.Name is "read" or "ls" or "find" or "grep";
        assembler.AddToolResult(call.Id, result);
        await recordPending(scope.TurnId).ConfigureAwait(false);
        observer?.OnToolResult(record.SessionId, scope.TurnId, call.Name, result.IsError, result.WebSources);
    }

    private static async Task RunCallAsync(ToolCallRunner calls, ToolCallBlock call, CancellationToken cancellationToken)
    {
        try
        {
            await calls.RunAsync(call, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The turn is being cancelled. Whatever the call had become is journaled with its outcome.
        }
    }
}
