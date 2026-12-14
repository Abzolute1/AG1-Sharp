using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// The wording of a later build that was changed on purpose (design spec AC-4.29 to AC-4.31): another
/// way of putting an answer together from its response, another envelope layout, another stub header, a
/// preview cut to a fraction, no salient lines at all, other marker texts and another tail. Every text it
/// produces differs from what <see cref="FormRenderer"/> produces for the same input, so anything a test
/// finds unchanged was read from storage and not worded again.
/// </summary>
internal sealed class MutatedRenderer : IFormRenderer
{
    /// <summary>What every text this build words carries.</summary>
    public const string Sign = "(v2 wording)";

    /// <summary>What this build adds to every piece of text it puts into an answer.</summary>
    public const string AnswerSign = " (put together by a later build)";

    private const int PreviewKept = 40;

    private static readonly FormRenderer Usual = FormRenderer.Default;

    /// <summary>How many responses this build has put together into answers.</summary>
    public int Answers { get; private set; }

    // The same answer, with every text block worded differently. The tool calls are the model's and stay.
    public ModelResponse Answer(IReadOnlyList<ModelEvent> events)
    {
        Answers++;
        ModelResponse usual = Usual.Answer(events);
        return usual with { Message = new AssistantMessage([.. usual.Message.Blocks.Select(static block => block is TextBlock text ? new TextBlock(text.Text + AnswerSign) : block)]) };
    }

    public ToolResultMessage Result(string toolCallId, string source, OperationId? operationId, string content, bool isError, string boundary)
    {
        ToolResultMessage usual = Usual.Result(toolCallId, source, operationId, content, isError, boundary);
        return usual with { Content = usual.Content.Replace("<untrusted source=", $"<untrusted {Sign} source=", StringComparison.Ordinal) };
    }

    public ModelMessage? Reduce(BranchItem item, Rung rung, string boundary)
    {
        if (rung == Rung.Verbatim || Usual.Reduce(item, rung, boundary) is not ToolResultMessage usual)
        {
            return Usual.Reduce(item, rung, boundary);
        }

        // Another header, a shorter preview, and the salient lines left out.
        IEnumerable<string> lines = usual.Content.Split('\n')
            .Where(static line => !line.StartsWith("salient:", StringComparison.Ordinal) && !line.StartsWith("  ", StringComparison.Ordinal))
            .Select(static line => line.StartsWith("preview: ", StringComparison.Ordinal) ? line[..Math.Min(line.Length, "preview: ".Length + PreviewKept)] : line)
            .Select(static line => line.Replace(StubText.Header, $"[stored elsewhere {Sign}]", StringComparison.Ordinal).Replace("[stored result evicted", $"[evicted {Sign}", StringComparison.Ordinal));
        return usual with { Content = string.Join('\n', lines) };
    }

    public UserMessage Catalog(int rounds, long bytes, string? archiveId, string boundary) => new(Usual.Catalog(rounds, bytes, archiveId, boundary).Text + "\n" + Sign);

    public UserMessage Custody(string stretches, string? archiveId, string boundary) => new(Usual.Custody(stretches, archiveId, boundary).Text + "\n" + Sign);

    public UserMessage Summary(CompactionSummary summary, string boundary) => new(Usual.Summary(summary, boundary).Text + "\n" + Sign);

    public UserMessage Archived(string archiveId, string content, string boundary) => new(Usual.Archived(archiveId, content, boundary).Text + "\n" + Sign);

    public UserMessage SummaryPart(int part, int parts) => new(Usual.SummaryPart(part, parts).Text + "\n" + Sign);

    public UserMessage SummaryInstruction(IReadOnlyList<string> required, string? wrong) => new(Usual.SummaryInstruction(required, wrong).Text + "\n" + Sign);

    public UserMessage OfferInput(string answerTail) => new(Usual.OfferInput(answerTail).Text + "\n" + Sign);

    public TailMessage Tail(ContextTail tail) => new(Usual.Tail(tail).Text.Replace("<harness-state>", $"<harness-state>\nwording: {Sign}", StringComparison.Ordinal));
}
