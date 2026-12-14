using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Context;

/// <summary>
/// Everything in the kernel that words a message for the model: an answer put together from the events of a
/// response, the envelope of a tool result, the forms that stand in a reduced message's place, the two
/// markers, and the tail. It is called once for each message, when that message is first produced; the result
/// is stored and from then on only read (design spec §7.12.5, CV-8). Nothing that loads or replays a conversation holds one of these, so a build that words things
/// differently changes what it writes from now on and nothing it wrote before.
/// </summary>
internal interface IFormRenderer
{
    /// <summary>The answer the events of one response describe. Called once, when the response completes.</summary>
    ModelResponse Answer(IReadOnlyList<ModelEvent> events);

    /// <summary>The message a tool result is first shown as: its text inside the envelope.</summary>
    ToolResultMessage Result(string toolCallId, string source, OperationId? operationId, string content, bool isError, string boundary);

    /// <summary>
    /// The message that stands in <paramref name="item"/>'s place at <paramref name="rung"/>; null when the rung
    /// removes it. At <see cref="Rung.Verbatim"/> this is the message as written, unchanged.
    /// </summary>
    ModelMessage? Reduce(BranchItem item, Rung rung, string boundary);

    /// <summary>
    /// The catalog-boundary marker for <paramref name="rounds"/> pruned rounds with <paramref name="bytes"/> bytes of stored results, which
    /// names the archive of what left there (audit 2026-12-02, X4); pass 1's marker of all pruned rounds when <paramref name="archiveId"/> is null.
    /// </summary>
    UserMessage Catalog(int rounds, long bytes, string? archiveId, string boundary);

    /// <summary>
    /// The custody marker that names the archived stretches <paramref name="stretches"/> and the archive of what was archived last (X4);
    /// pass 1's when <paramref name="archiveId"/> is null.
    /// </summary>
    UserMessage Custody(string stretches, string? archiveId, string boundary);

    /// <summary>The summary marker of an activated compaction (plan revision 48, C2).</summary>
    UserMessage Summary(CompactionSummary summary, string boundary);

    /// <summary>
    /// The instruction that ends a summary request (C7): the ids that must be named, and on a retry what was wrong
    /// with the first summary (C9).
    /// </summary>
    UserMessage SummaryInstruction(IReadOnlyList<string> required, string? wrong);

    /// <summary>
    /// What an archive holds, as a summary request is given it after the marker that names it (audit 2026-12-02, X4): the archived text is
    /// part of what a summary covers. Data inside the envelope.
    /// </summary>
    UserMessage Archived(string archiveId, string content, string boundary);

    /// <summary>The first message of one part of a summary request that is asked in parts (V14): which part of how many.</summary>
    UserMessage SummaryPart(int part, int parts);

    /// <summary>
    /// The only message of a decision offer's request (2026-12-10): the end of the answer that asked the owner a question, which the
    /// request turns into a question, a short explanation and two or three replies.
    /// </summary>
    UserMessage OfferInput(string answerTail);

    /// <summary>The request-local tail as the last message of a request.</summary>
    TailMessage Tail(ContextTail tail);
}
