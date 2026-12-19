using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Context;

/// <summary>One compiled request and what must be stored and journaled before it is sent (design spec §7.12.2, §7.12.5).</summary>
/// <param name="Request">The request.</param>
/// <param name="Digest">The digest that identifies exactly this request.</param>
/// <param name="Pending">Every part of the request the blob store does not hold yet; stored first.</param>
/// <param name="Events">
/// What goes in the one batch that ends with <c>turn.model_requested</c>: a rebase when there is one, the new
/// ledger entries, and <c>context.compiled</c> last.
/// </param>
/// <param name="ProtectedTokens">The estimated tokens of the protected part of the conversation, which no rung below R7 reduces.</param>
internal sealed record CompiledContext(
    ModelRequest Request,
    Sha256Digest Digest,
    PendingRecords Pending,
    IReadOnlyList<EventPayload> Events,
    int ProtectedTokens = 0)
{
    /// <summary>Costs outside the tokenizer for one image action. Otherwise the ordinary pictures in the history count.</summary>
    public int? ImageAllowance { get; init; }

    /// <summary>The <c>context.compiled</c> event of the request.</summary>
    public ContextCompiled Compiled => (ContextCompiled)Events[^1];

    /// <summary>The working memory the request was compiled under: its target, low water, margin and the trigger of R7 (audit 2026-12-02).</summary>
    public Compiler.WorkingMemory Memory { get; init; } = new(int.MaxValue, 0, int.MaxValue, int.MaxValue, 0);

    /// <summary>What the compile returned: the projection, with the position of each of its messages, and its markers (V14).</summary>
    public Compiler.CompileResult? Result { get; init; }

    /// <summary>
    /// The calibration factor the estimate was multiplied by when no provider's count stands behind it yet and it raises the estimate; null
    /// otherwise. A request is never refused for an estimate such a factor alone made too large: the gate decides on the estimate without
    /// it, and the provider's answer, or its overflow error and the resend after a compaction, decides the rest.
    /// </summary>
    public decimal? UnprovenFactor { get; init; }

    /// <summary>What the rewrite scheduler allowed the compile (context pass 2B); null when nothing scheduled it.</summary>
    public Working.RewritePlan? Plan { get; init; }

    /// <summary>The digest of the request's messages, from which its digest is taken with its output limit; null when it is not known.</summary>
    public Sha256Digest? MessagesDigest { get; init; }

    /// <summary>
    /// This request sent with the output limit that the room left after <paramref name="figure"/> tokens of prompt gives (row D-P8-95): a
    /// server's exact count can find the prompt larger than its estimate, and the answer then gets less room. The request's digest, the
    /// journaled parts and the panel's reserve follow the limit; nothing else of the request changes.
    /// </summary>
    public CompiledContext WithRoomAfter(long figure)
    {
        int limit = Memory.LimitFor(figure);
        if (limit == Request.MaxOutputTokens || MessagesDigest is not { } messages || Compiled.Parts is not { } parts)
        {
            return this;
        }

        Sha256Digest digest = Sha256Digest.Compute(ModelCodec.EncodeSummary(Request.Effort, limit, Request.Messages.Count, messages, parts.System, parts.Tools, parts.Instructions?.Digest));
        ContextCompiled compiled = Compiled with
        {
            RequestDigest = digest,
            Parts = parts with { MaxOutputTokens = limit },
            Compile = Compiled.Compile is { View: { } view } report ? report with { View = view with { Reserved = limit } } : Compiled.Compile,
        };
        return this with { Request = Request with { MaxOutputTokens = limit }, Digest = digest, Events = [.. Events.Take(Events.Count - 1), compiled] };
    }
}
