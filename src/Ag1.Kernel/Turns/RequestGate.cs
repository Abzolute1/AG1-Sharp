using Ag1.Domain.Errors;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Turns;

/// <summary>
/// What leaves for the model fits the model (audit 2026-12-02, V4; design spec §7.12.5 CV-4): a request whose estimate, with
/// the output limit and the margin, is above the model's window is never sent. The turn first compacts and compiles again; a
/// request still above it ends the turn with <see cref="ErrorCodes.ContextTooLarge"/>, naming how large the content is that no
/// reduction can take away. The margin is the one the session's working memory sizes from how far its estimates erred (V13), and
/// near the edge an exact count, where the model's server offers one, decides instead of the estimate.
/// </summary>
/// <remarks>
/// A calibration factor no provider's count stands behind yet — a seed from one short message — is a prior, not evidence: the gate
/// decides on the estimate without it, so a first message to a model never fails for an estimate alone. Should the request in fact
/// overflow, the provider says so, and the turn compacts and sends it once more.
/// </remarks>
internal static class RequestGate
{
    /// <summary>
    /// The figure the gate decides by: the server's exact count when one was taken; otherwise the estimate, without a calibration
    /// factor that is only a prior.
    /// </summary>
    public static long Figure(CompiledContext compiled) =>
        compiled.Compiled.Stats.ExactTokens
            ?? (compiled.UnprovenFactor is { } prior
                ? (long)Math.Ceiling(compiled.Compiled.Stats.EstimatedTokens / prior)
                : compiled.Compiled.Stats.EstimatedTokens);

    /// <summary>Whether <paramref name="compiled"/>, an answer of the output limit and the margin fit the window.</summary>
    public static bool Fits(CompiledContext compiled) =>
        compiled.Compiled.Stats.ExactTokens is { } exact
            ? exact + compiled.Memory.Output + WorkingMemory.FloorMargin(compiled.Memory.Window) <= compiled.Memory.Window
            : compiled.Memory.Fits(Figure(compiled));

    /// <summary>
    /// Whether the request is to be summarised before it is sent (X7): its estimate is above the trigger of R7, which is above the target,
    /// or it does not fit the window. A request over its target and under the trigger is sent as it is.
    /// </summary>
    public static bool Summarises(CompiledContext compiled) =>
        Figure(compiled) > compiled.Memory.Trigger || !Fits(compiled);

    /// <summary>
    /// Whether the estimate of <paramref name="compiled"/> is near enough the edge of the window that an exact count is worth asking for (V13):
    /// within twice the margin of what fits with the output floor; and, where the output limit a request is sent with depends on its size (row
    /// D-P8-95), wherever a count of twice the estimate would cut that limit: text a tokenizer splits finely is counted at up to twice its
    /// estimate (the log reads of the live run of 2026-12-04 at 1.4 to 1.6 times), and the limit is sized from the count.
    /// </summary>
    public static bool NearEdge(CompiledContext compiled)
    {
        WorkingMemory memory = compiled.Memory;
        long slack = 2L * Math.Max(memory.Margin, WorkingMemory.FloorMargin(memory.Window));
        long room = memory.Window - memory.Output - memory.Margin;
        long whole = memory.Window - memory.Ceiling - memory.Margin;
        long from = memory.Ceiling > memory.Output ? (whole - slack) / 2 : room - slack;
        long estimate = compiled.Compiled.Stats.EstimatedTokens;
        return estimate >= from && estimate <= room + slack;
    }

    /// <summary>The failure of a request that does not fit even after the turn compacted what it could.</summary>
    public static Ag1Exception TooLarge(CompiledContext compiled)
    {
        long estimate = Figure(compiled);
        int window = compiled.Memory.Window;
        long fixedTokens = compiled.Compiled.Compile?.FixedTokens ?? 0;
        return new Ag1Exception(
            ErrorCodes.ContextTooLarge,
            $"The next request is estimated at {estimate} tokens; with the least room an answer is given, {compiled.Memory.Output} tokens, and a margin of {compiled.Memory.Margin} it does not fit the model's context window of {window} tokens. "
            + $"The system prompt, the tool definitions and the harness state take {fixedTokens} tokens, and the protected part of the conversation (the current message, the latest answers with what is left of their results once they are set aside, the leased results) {compiled.ProtectedTokens} tokens. "
            + "Nothing was sent: shorten the message, release a lease, or choose a model with a larger window.");
    }
}
