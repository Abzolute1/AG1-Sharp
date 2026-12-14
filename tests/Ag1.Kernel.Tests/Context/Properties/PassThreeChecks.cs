using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// The invariants of context virtualization pass 2B, checked on every request of a generated session compiled under the rewrite
/// scheduler: I27 between rewrites the sent prefix only grows, byte for byte; I28 a rewrite says truly whether it reached its low-water
/// mark; I29 Auto's decision is the function of its journaled inputs; I30 the view by kind adds up exactly to what the gate decides by;
/// I31 a result shaped on arrival never enters the view whole. Each returns what is wrong.
/// </summary>
internal static class PassThreeChecks
{
    /// <summary>
    /// I27: within a turn, a request that journals no rebase sends every message of the request before it, byte for byte, in the same
    /// places, and only adds after them; and a rebase within a turn is the guard's or a free one on a cold cache, never a trim.
    /// </summary>
    public static IEnumerable<string> AppendOnly(ModelRequest? previous, CompiledContext compiled, int number)
    {
        ContextRebased? rebased = compiled.Events.OfType<ContextRebased>().FirstOrDefault();
        if (number > 1 && rebased is { Reason: RebaseReason.Pressure, Rewrite: not { Trigger: RewriteTrigger.Headroom or RewriteTrigger.ColdCache } })
        {
            yield return Say($"I27: request {number} rewrote within its turn for {rebased.Rewrite?.Trigger.ToString() ?? "no scheduled reason"}");
        }

        // A compaction, the last resort, journals its rebase before the compile, which then reports itself a rebase.
        if (number == 1 || previous is null || rebased is not null || compiled.Compiled.Compile!.Rebase)
        {
            yield break;
        }

        IReadOnlyList<ModelMessage> now = compiled.Request.Messages;
        if (now.Count < previous.Messages.Count)
        {
            yield return Say($"I27: request {number} has {now.Count} messages, fewer than the {previous.Messages.Count} before it, with no rewrite");
            yield break;
        }

        for (int index = 0; index < previous.Messages.Count; index++)
        {
            if (!ModelCodec.EncodeMessage(previous.Messages[index]).AsSpan().SequenceEqual(ModelCodec.EncodeMessage(now[index])))
            {
                yield return Say($"I27: request {number} changed message {index} that the request before it sent, with no rewrite");
                yield break;
            }
        }
    }

    /// <summary>
    /// I28: a rewrite's report says it reached the low-water mark exactly when the request, as the mark measures it, is at or below it: the
    /// estimate less the harness states kept in place where those stand outside the target (2026-12-11; I9 and I13 check that part).
    /// </summary>
    public static IEnumerable<string> Reached(CompiledContext compiled)
    {
        long measured = compiled.Compiled.Stats.EstimatedTokens - Kernel.Context.Working.RewriteScheduler.OffTarget(compiled.Compiled);
        if (compiled.Events.OfType<ContextRebased>().FirstOrDefault() is { Rewrite: { } rewrite }
            && rewrite.ReachedLowWater != (measured <= compiled.Compiled.Compile!.LowWater))
        {
            yield return Say($"I28: a rewrite says it reached low water {rewrite.ReachedLowWater} at {measured} tokens against {compiled.Compiled.Compile!.LowWater}");
        }
    }

    /// <summary>I29: a decision Auto made is the one its journaled inputs give, and the working memory compiled under is the one reported.</summary>
    public static IEnumerable<string> Replayed(CompiledContext compiled)
    {
        CompileReport report = compiled.Compiled.Compile!;
        if (report.Working is { Inputs: { } inputs } working)
        {
            WorkingChoice again = AutoController.Decide(inputs);
            if ((again.Ceiling, again.LowWater, again.Reason) != ((int)working.Ceiling, (int)working.LowWater, working.Reason))
            {
                yield return Say($"I29: Auto decided {working.Ceiling}/{working.LowWater} ({working.Reason}) and its inputs give {again.Ceiling}/{again.LowWater} ({again.Reason})");
            }
        }

        if (report.Working is { } used && (used.Ceiling, used.LowWater) != (report.Target, report.LowWater))
        {
            yield return Say($"I29: the working memory reported is {used.Ceiling}/{used.LowWater} and the compile was under {report.Target}/{report.LowWater}");
        }
    }

    /// <summary>I30: the seven kinds of the view add up exactly to its total, and the total is what the gate decides by.</summary>
    public static IEnumerable<string> Summed(CompiledContext compiled)
    {
        if (compiled.Compiled.Compile!.View is not { } view)
        {
            yield return Say("I30: the compile reports no view");
            yield break;
        }

        long sum = view.SystemPrompt + view.Tools + view.McpTools + view.Memory + view.WorkingState + view.Messages + view.ToolResults;
        long[] parts = [view.SystemPrompt, view.Tools, view.McpTools, view.Memory, view.WorkingState, view.Messages, view.ToolResults];
        if (sum != view.Total || view.Total != RequestGate.Figure(compiled) || parts.Any(static part => part < 0))
        {
            yield return Say($"I30: the view's kinds add up to {sum}, its total is {view.Total} and the gate decides by {RequestGate.Figure(compiled)}");
        }
    }

    /// <summary>
    /// I31: a result large enough to be shaped as it arrived is never sent whole, unless a lease keeps it whole or it was sent whole before
    /// the scheduler (a journal of an earlier build).
    /// </summary>
    public static IEnumerable<string> NeverWhole(CompiledContext compiled)
    {
        if (compiled.Result is not { } result)
        {
            yield break;
        }

        foreach (ToolResultMessage sent in compiled.Request.Messages.OfType<ToolResultMessage>())
        {
            if (EnvelopeText.Inner(sent.Content) is { } inner && sent.Content.StartsWith("<untrusted source=\"tool:", StringComparison.Ordinal) && ArrivalRule.Shapes(Tool(sent.Content), System.Text.Encoding.UTF8.GetByteCount(inner)))
            {
                yield return Say($"I31: a result of {inner.Length} units was sent whole although it is shaped as it arrives ({result.Projection.Count} messages)");
            }
        }
    }

    private static string Tool(string content)
    {
        int start = content.IndexOf("tool:", StringComparison.Ordinal) + 5;
        int end = content.IndexOf('"', start);
        return content[start..end];
    }

    private static string Say(string text) => string.Create(CultureInfo.InvariantCulture, $"{text}");
}
