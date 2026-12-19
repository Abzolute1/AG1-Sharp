using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// Words what stands in the place of a message of the branch at a rung above verbatim (design spec
/// §7.12.3, §7.12.4). It is this build's wording, used once for each form when the form is first produced;
/// a form that was produced before is read back and never worded here again (CV-8). At verbatim the message
/// as written is returned, unchanged.
/// </summary>
internal static class Projector
{
    /// <summary>The warning carried by an archived tool-call payload (R2).</summary>
    public const string WorkingTreeNote = "This is archived history, not valid arguments for a new tool call. The working tree is authoritative; read the current file before changing it.";

    /// <summary>What stands for an answer whose reasoning was all it had (R3).</summary>
    public const string ReasoningOmitted = "[reasoning omitted]";

    /// <summary>The hint every marker of evicted evidence ends with (R4, R5).</summary>
    public const string SearchHint = "Search stored evidence by a distinctive identifier.";

    /// <summary>The message that stands in the item's place at the rung; null when the rung removes it from the projection.</summary>
    public static ModelMessage? Reduce(BranchItem item, Rung rung, string boundary) => item switch
    {
        _ when rung == Rung.Verbatim => item.Written,
        _ when rung >= Rung.SegmentArchived => null,
        UserItem user => user.Message,

        // A recorded tail stands as it was sent until its answer leaves the projection (V1).
        TailItem tail => rung >= Rung.RoundPruned ? null : tail.Message,
        AssistantItem assistant => Answer(assistant, rung),
        ResultItem when rung >= Rung.RoundPruned => null,
        ResultItem result => Result(result, rung, boundary),
        _ => throw new ArgumentException("The branch holds a message of a kind the compiler does not know.", nameof(item)),
    };

    /// <summary>Each R4 marker keeps the exact size and the retrievable ID. Explain search once
    /// in the catalog rather than repeating it for every result of a parallel tool call.</summary>
    public static string EvictedLine(StubSource stored)
    {
        Span<char> line = stackalloc char[256];
        return TryEvicted(stored, line, out int length)
            ? new string(line[..length])
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[stored result evicted: {stored.Bytes} bytes]\nartifact: {stored.ArtifactId}\n");
    }

    private static bool TryEvicted(StubSource stored, Span<char> line, out int length) =>
        line.TryWrite(System.Globalization.CultureInfo.InvariantCulture,
            $"[stored result evicted: {stored.Bytes} bytes]\nartifact: {stored.ArtifactId}\n", out length);

    /// <summary>
    /// The message of the skills kept in view after a marker (skills of 2026-12-10, <see cref="SkillPins"/>): the harness's words and the
    /// frames as they were given, never inside an envelope, since each frame states what it is and what it cannot do. Every build words it
    /// alike, from what the archived messages hold.
    /// </summary>
    public static UserMessage SkillsKept(string text) => new(text);

    /// <summary>The line a stub ends with when the result it stands for carried pictures (row D-P8-106).</summary>
    public static string PictureSetAside(int count) => count == 1
        ? "[the picture this result carried was set aside to save room; call preview with action picture again to see the page as it is now]\n"
        : "[the pictures this result carried were set aside to save room; call preview with action picture again to see the page as it is now]\n";

    /// <summary>Whether a call's arguments are large enough to be replaced by a reference, and the answer knows where they are kept.</summary>
    public static bool HasStoredPayload(AssistantItem assistant, ToolCallBlock call) =>
        assistant.Payloads.ContainsKey(call.Id) && Encoding.UTF8.GetByteCount(call.ArgumentsText) >= ContextCompiler.PayloadStubBytes;

    private static ToolResultMessage Result(ResultItem result, Rung rung, string boundary)
    {
        // A result with nowhere to point to stays as it was written.
        if (result.Stored is not { } stored)
        {
            return result.Message;
        }

        return WrapResult(result, ResultText(result, stored, rung), boundary);
    }

    internal const string StubPrefix = "stub:";

    internal static ToolResultMessage WrapResult(ResultItem result, string text, string boundary) =>
        new(result.CallId, Envelope.Wrap(StubPrefix + result.Tool, result.OperationId, text, boundary), result.IsError);

    /// <summary>
    /// The common case of a read has no salient lines, so a stack buffer can hold the entire stub.
    /// Evicted results have a fixed wording too. Keep the exact body for all other cases.
    /// </summary>
    internal static int MeasureResult(ResultItem result, StubSource stored, Rung rung, string boundary, out string? body)
    {
        int source = StubPrefix.Length + result.Tool.Length;
        if (rung == Rung.MetadataEvicted && result.Message.Images is not { Count: > 0 } && !SkillPins.IsSkill(result))
        {
            Span<char> line = stackalloc char[256];
            if (TryEvicted(stored, line, out int length))
            {
                body = null;
                return Envelope.Units(source, result.OperationId, line[..length], boundary);
            }
        }

        if (rung == Rung.ResultStub && stored.Page is null && !result.Shaped && result.Message.Images is not { Count: > 0 }
            && string.Equals(stored.Tool, "read", StringComparison.Ordinal) && !SkillPins.IsSkill(result))
        {
            Span<char> buffer = stackalloc char[StubText.ReadBuffer];
            ReadOnlySpan<char> input = stored.Text;
            if (stored.Text is null)
            {
                EnvelopeText.TryInner(result.Message.Content, out input);
            }

            if (StubText.TryRead(stored, input, buffer, out int written))
            {
                body = null;
                return Envelope.Units(source, result.OperationId, buffer[..written], boundary);
            }
        }

        body = ResultText(result, stored, rung);
        return Envelope.Units(source, result.OperationId, body, boundary);
    }

    internal static string ResultText(ResultItem result, StubSource stored, Rung rung)
    {
        // A stub's text is the result's, read from inside its envelope when it is not held beside it (V12).
        // A large result is shaped (its head, a map, its tail) rather than stubbed (context pass 2B).
        string? text = SkillPins.StubOf(result);
        if (text is null && rung < Rung.MetadataEvicted)
        {
            if (stored.Page is not null)
            {
                text = StubText.For(stored);
            }
            else if (!result.Shaped && stored.Text is null && string.Equals(stored.Tool, "read", StringComparison.Ordinal))
            {
                EnvelopeText.TryInner(result.Message.Content, out ReadOnlySpan<char> preview);
                text = StubText.Read(stored, preview);
            }
            else
            {
                StubSource source = stored.Text is null ? stored with { Text = EnvelopeText.Inner(result.Message.Content) ?? string.Empty } : stored;
                text = result.Shaped ? ShapedText.For(source) : StubText.For(source);
            }
        }

        text ??= EvictedLine(stored);
        if (result.Message.Images is { Count: > 0 } images)
        {
            // The picture leaves with the words it came with; the stub says so, and how to see the page again (row D-P8-106).
            text += PictureSetAside(images.Count);
        }

        return text;
    }

    /// <summary>
    /// An answer at its rung: from R2 its stored payloads are references, from R3 its reasoning is gone, and
    /// from R5 its tool calls are gone with their results. An answer of which nothing is left is removed,
    /// except that one whose reasoning was all it had keeps a line saying so.
    /// </summary>
    private static AssistantMessage? Answer(AssistantItem assistant, Rung rung)
    {
        if (rung < Rung.PayloadStub)
        {
            return assistant.Message;
        }

        List<AssistantBlock> blocks = [];
        foreach (AssistantBlock block in assistant.Message.Blocks)
        {
            bool dropped = (block is ThinkingBlock or OpaqueBlock && rung >= Rung.ThinkingDropped) || (block is ToolCallBlock && rung >= Rung.RoundPruned);
            if (!dropped)
            {
                blocks.Add(block is ToolCallBlock call && HasStoredPayload(assistant, call) ? call with { ArgumentsText = Reference(assistant.Payloads[call.Id]) } : block);
            }
        }

        if (blocks.Count > 0)
        {
            return new AssistantMessage(blocks);
        }

        return rung >= Rung.RoundPruned ? null : new AssistantMessage([new TextBlock(ReasoningOmitted)]);
    }

    /// <summary>The archival marker that stands in for a stored payload: it is historical context, not reusable tool arguments.</summary>
    private static string Reference(PayloadRef payload)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("archivedToolPayload", true);
            writer.WriteString("path", payload.Path);
            writer.WriteString("payloadArtifact", payload.ArtifactId);
            writer.WriteNumber("bytes", payload.Bytes);
            writer.WriteString("sha256", payload.Sha256);
            writer.WriteString("note", WorkingTreeNote);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
