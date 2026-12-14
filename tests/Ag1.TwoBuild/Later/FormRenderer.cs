using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Context;

/// <summary>
/// The wording of a later build, compiled into this binary in the place of the kernel's own
/// <c>FormRenderer</c> (design spec AC-4.29): it puts an answer together differently, lays the envelope out
/// differently, words a stub differently and without salient lines, and adds to the markers and the tail.
/// Every text it produces differs from what the build before it produced for the same input.
/// </summary>
internal sealed class FormRenderer : IFormRenderer
{
    /// <summary>What every text this build words carries.</summary>
    public const string Sign = "(v2 wording)";

    /// <summary>What this build adds to every piece of text it puts into an answer.</summary>
    public const string AnswerSign = " (put together by a later build)";

    private const int PreviewKept = 40;

    private FormRenderer()
    {
    }

    /// <summary>The one renderer of a build.</summary>
    public static FormRenderer Default { get; } = new();

    /// <inheritdoc />
    public ModelResponse Answer(IReadOnlyList<ModelEvent> events)
    {
        ModelResponse read = ResponseReader.Read(events);
        return read with { Message = new AssistantMessage([.. read.Message.Blocks.Select(static block => block is TextBlock text ? new TextBlock(text.Text + AnswerSign) : block)]) };
    }

    /// <inheritdoc />
    public ToolResultMessage Result(string toolCallId, string source, OperationId? operationId, string content, bool isError, string boundary) =>
        new(toolCallId, Envelope.Wrap(source, operationId, content, boundary).Replace("<untrusted source=", $"<untrusted {Sign} source=", StringComparison.Ordinal), isError);

    /// <inheritdoc />
    public ModelMessage? Reduce(BranchItem item, Rung rung, string boundary)
    {
        if (rung == Rung.Verbatim || Projector.Reduce(item, rung, boundary) is not ToolResultMessage usual)
        {
            return Projector.Reduce(item, rung, boundary);
        }

        IEnumerable<string> lines = usual.Content.Split('\n')
            .Where(static line => !line.StartsWith("salient:", StringComparison.Ordinal) && !line.StartsWith("  ", StringComparison.Ordinal))
            .Select(static line => line.StartsWith("preview: ", StringComparison.Ordinal) ? line[..Math.Min(line.Length, "preview: ".Length + PreviewKept)] : line)
            .Select(static line => line.Replace(StubText.Header, $"[stored elsewhere {Sign}]", StringComparison.Ordinal).Replace("[stored result evicted", $"[evicted {Sign}", StringComparison.Ordinal));
        return usual with { Content = string.Join('\n', lines) };
    }

    /// <inheritdoc />
    public UserMessage Catalog(int rounds, long bytes, string? archiveId, string boundary) =>
        new(Envelope.Wrap(Envelope.HarnessSource, null, Markers.CatalogText(rounds, bytes, archiveId), boundary) + "\n" + Sign);

    /// <inheritdoc />
    public UserMessage Custody(string stretches, string? archiveId, string boundary) =>
        new(Envelope.Wrap(Envelope.HarnessSource, null, Markers.CustodyText(stretches, archiveId), boundary) + "\n" + Sign);

    public UserMessage Summary(CompactionSummary summary, string boundary) =>
        new(Envelope.Wrap(Envelope.HarnessSource, null, Markers.SummaryText(summary), boundary) + "\n" + Sign);

    public UserMessage Archived(string archiveId, string content, string boundary) =>
        new(Envelope.Wrap(Envelope.HarnessSource, null, $"[archive {archiveId}, {Sign}]\n{content}", boundary));

    public UserMessage SummaryPart(int part, int parts) => new($"Part {part}/{parts}. {Sign}");

    public UserMessage SummaryInstruction(IReadOnlyList<string> required, string? wrong) =>
        new("Compact the context: call submit_summary once, naming " + string.Join(", ", required) + (wrong is null ? "." : ". Rejected before: " + wrong) + "\n" + Sign);

    public UserMessage OfferInput(string answerTail) => new("<answer " + Sign + ">\n" + answerTail + "\n</answer>");

    /// <inheritdoc />
    public TailMessage Tail(ContextTail tail) => new(tail.Render().Replace("<harness-state>", $"<harness-state>\nwording: {Sign}", StringComparison.Ordinal));
}
