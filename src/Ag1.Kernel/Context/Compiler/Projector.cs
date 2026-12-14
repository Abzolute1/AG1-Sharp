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

    /// <summary>The one line that stands for a stub that was evicted (R4). It still names the artifact, so nothing is lost.</summary>
    public static string EvictedLine(StubSource stored) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[stored result evicted: 1 artifact, {stored.Bytes} bytes. {SearchHint}]\nartifact: {stored.ArtifactId}\n");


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

        // A stub's text is the result's, read from inside its envelope when it is not held beside it (V12).
        // A large result is shaped (its head, a map, its tail) rather than stubbed (context pass 2B).
        StubSource source = stored.Text is null ? stored with { Text = EnvelopeText.Inner(result.Message.Content) ?? string.Empty } : stored;
        string text = SkillPins.StubOf(result) ?? (rung >= Rung.MetadataEvicted ? EvictedLine(stored) : result.Shaped && stored.Page is null ? ShapedText.For(source) : StubText.For(source));
        if (result.Message.Images is { Count: > 0 } images)
        {
            // The picture leaves with the words it came with; the stub says so, and how to see the page again (row D-P8-106).
            text += PictureSetAside(images.Count);
        }

        return new ToolResultMessage(result.CallId, Envelope.Wrap("stub:" + result.Tool, result.OperationId, text, boundary), result.IsError);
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
