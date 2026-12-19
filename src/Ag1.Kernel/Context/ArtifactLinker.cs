using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context;

/// <summary>
/// Gives the messages of a branch somewhere to point to before they can be reduced (design spec §7.12.3):
/// an artifact for the text of a tool result that may one day be replaced by a stub, and one for the large
/// arguments of a call that changes a file. An artifact's content is stored when the artifact is recorded and
/// is those bytes from then on (CV-8): the text a result was shown with, the arguments a call was shown with.
/// An artifact that was recorded before is found again by the message it belongs to.
/// </summary>
internal sealed class ArtifactLinker
{
    private const string PathArgument = "path";
    private const string ArtifactTool = "artifact";
    private const string Opening = "<untrusted source=\"tool:" + ArtifactTool + "\"";
    private const string Closing = "\n</untrusted boundary=";
    private const string OperationAttribute = " op=\"";

    /// <summary>The first line of a page the <c>artifact</c> tool's <c>read</c> shows (<c>ArtifactSpec.Render</c>).</summary>
    private static readonly Regex PageLine = new(
        "^artifact (?<id>art_[0-9a-f]{32}): bytes (?<from>[0-9]{1,18}) to (?<to>[0-9]{1,18}) of (?<total>[0-9]{1,18})(; next offset [0-9]{1,18}|; the end)$",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1));
    private const int MaxCallIdLength = 256;

    private readonly SessionRecord _record;
    private readonly IToolCatalog _catalog;
    private readonly IIdSource _ids;

    public ArtifactLinker(SessionRecord record, IToolCatalog catalog, IIdSource ids)
    {
        _record = record;
        _catalog = catalog;
        _ids = ids;
    }

    /// <summary>
    /// The conversation with every result whose artifact is leased now marked so (P4.4 contract 6; revision 38, S2):
    /// the compiler keeps such results and their calls protected, newest first, within its lease budget.
    /// </summary>
    public IReadOnlyList<BranchItem> WithLeases(List<BranchItem> branch)
    {
        var leased = new HashSet<string>(_record.Shelf.ActiveLeases.Select(static lease => lease.ArtifactId.ToString()), StringComparer.Ordinal);
        // Only the temporary view below marks leases. The stored branch is always unmarked.
        if (leased.Count == 0)
        {
            return branch;
        }

        return [.. branch.Select(item => item is ResultItem { Stored: { } stored } result && result.Leased != leased.Contains(stored.ArtifactId)
            ? result with { Leased = !result.Leased }
            : item)];
    }

    /// <summary>
    /// The result with the artifact of its text: <paramref name="text"/>, or, when it is null, the text inside the result's envelope, which
    /// the artifact's digest showed to be the same (audit 2026-12-02, V12).
    /// </summary>
    public static ResultItem Attach(ResultItem item, ArtifactRecorded artifact, string? text) => item with
    {
        Stored = new StubSource(artifact.ArtifactId.ToString(), artifact.Tool, text, artifact.Bytes, Hex(artifact.Sha256), artifact.FileReference, artifact.Lines),
    };

    /// <summary>Whether the text inside <paramref name="message"/>'s envelope is exactly the content of <paramref name="artifact"/>, by its digest.</summary>
    public static bool Enveloped(ToolResultMessage message, ArtifactRecorded artifact) =>
        EnvelopeText.Inner(message.Content) is { } inner && Sha256Digest.Compute(Encoding.UTF8.GetBytes(inner)) == artifact.Sha256;

    /// <summary>
    /// A result that was just written, with an artifact for its text when the text came from a tool and is large
    /// enough to be reduced. A new artifact and its content are added to <paramref name="pending"/>.
    /// </summary>
    public ResultItem Link(ResultItem item, string? content, ResultSource? file, PendingRecords pending)
    {
        if (item.Stored is not null || content is null || item.OperationId is not { } operation)
        {
            return item;
        }

        // A result with a picture always has its artifact, small as its words may be, so that the picture can be set aside (row D-P8-106).
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        if (bytes.Length < ContextCompiler.ResultStubBytes && item.Message.Images is not { Count: > 0 })
        {
            return item;
        }

        if (Page(item, content, bytes) is { } page)
        {
            // A page read back from an artifact records no new artifact (plan revision 55, E3).
            return page;
        }

        ArtifactRecorded? artifact = _record.Artifacts(item.Seq).FirstOrDefault(static known => known.Kind == ArtifactKind.Result);
        if (artifact is null)
        {
            artifact = new ArtifactRecorded(
                ArtifactId.New(_ids),
                ArtifactKind.Result,
                Sha256Digest.Compute(bytes),
                bytes.Length,
                item.Tool,
                operation,
                MessageSeq: item.Seq,
                FileReference: file is null ? null : $"file:{file.Path}@sha256:{file.Sha256}",
                Lines: file is null ? null : string.Create(CultureInfo.InvariantCulture, $"{file.FirstLine}-{file.LastLine}"));
            pending.Add(artifact, bytes);
        }

        return Attach(item, artifact, Enveloped(item.Message, artifact) ? null : content);
    }

    /// <summary>
    /// The answer with an artifact for each of its calls that changes a file with arguments large enough to be
    /// replaced by a reference. With no <paramref name="turn"/> the answer was read back from the journal, and
    /// only the artifacts that were recorded for it are attached.
    /// </summary>
    public AssistantItem Link(AssistantItem item, TurnId? turn, PendingRecords pending)
    {
        IReadOnlyList<ArtifactRecorded> known = _record.Artifacts(item.Seq);
        if (turn is null && known.Count == 0)
        {
            // On restore only an existing artifact may stand for a call.
            return item;
        }

        Dictionary<string, PayloadRef>? payloads = null;
        foreach (ToolCallBlock call in item.Message.Blocks.OfType<ToolCallBlock>())
        {
            if (Encoding.UTF8.GetByteCount(call.ArgumentsText) < ContextCompiler.PayloadStubBytes
                || call.Id.Length is 0 or > MaxCallIdLength
                || call.Id.Any(char.IsControl)
                || payloads?.ContainsKey(call.Id) == true
                || !_catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _)
                || prepared.PreviewArgsCanonical is null
                || !prepared.RuleArguments.TryGetValue(PathArgument, out string? path))
            {
                continue;
            }

            ArtifactRecorded? artifact = known.FirstOrDefault(one => one.Kind == ArtifactKind.Payload && !Archive.Is(one) && string.Equals(one.Selector, call.Id, StringComparison.Ordinal));
            if (artifact is null && turn is { } owner)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(call.ArgumentsText);
                artifact = new ArtifactRecorded(ArtifactId.New(_ids), ArtifactKind.Payload, Sha256Digest.Compute(bytes), bytes.Length, prepared.Entry.Name, TurnId: owner, Selector: call.Id, MessageSeq: item.Seq);
                pending.Add(artifact, bytes);
            }

            if (artifact is not null)
            {
                payloads ??= new Dictionary<string, PayloadRef>(StringComparer.Ordinal);
                payloads[call.Id] = new PayloadRef(path, artifact.ArtifactId.ToString(), artifact.Bytes, Hex(artifact.Sha256));
            }
        }

        return payloads is null ? item : item with { Payloads = payloads };
    }

    /// <summary>
    /// A recorded result with no artifact of its own, read back from the journal: when it is a page read back from one
    /// of the session's artifacts, the result as it was linked when it was written (E3); otherwise null.
    /// </summary>
    public ResultItem? Rehydrated(long seq, ToolResultMessage message, int budgetBytes)
    {
        string text = message.Content;
        int start = text.IndexOf('\n', StringComparison.Ordinal);
        int end = text.LastIndexOf(Closing, StringComparison.Ordinal);
        if (!text.StartsWith(Opening, StringComparison.Ordinal) || start < 0 || end <= start)
        {
            return null;
        }

        string content = text[(start + 1)..end];
        int op = text.IndexOf(OperationAttribute, StringComparison.Ordinal);
        int from = op + OperationAttribute.Length;
        OperationId? operation = op >= 0 && op < start && OperationId.TryParse(text[from..text.IndexOf('"', from)], out OperationId parsed) ? parsed : null;
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        return bytes.Length < ContextCompiler.ResultStubBytes ? null : Page(new ResultItem(seq, message, ArtifactTool, operation, bytes.Length, budgetBytes), content, bytes);
    }

    /// <summary>The result linked to the artifact it is a page of, when it is an <c>artifact read</c> page of one of the session's artifacts.</summary>
    private ResultItem? Page(ResultItem item, string content, byte[] bytes) =>
        string.Equals(item.Tool, ArtifactTool, StringComparison.Ordinal) && PageOf(content, out ArtifactId artifact, out PageRange? range) && _record.Shelf.Artifact(artifact) is not null
            ? item with { Stored = new StubSource(artifact.ToString(), item.Tool, content, bytes.Length, Hex(Sha256Digest.Compute(bytes)), Page: range) }
            : null;

    /// <summary>
    /// Whether <paramref name="content"/> is a page of the <c>artifact</c> tool's <c>read</c>: its first line names the
    /// artifact, the bytes shown and the artifact's size, and the next offset or the end, as the tool writes it.
    /// </summary>
    internal static bool PageOf(string content, out ArtifactId artifact, [NotNullWhen(true)] out PageRange? range)
    {
        (artifact, range) = (default, null);
        int end = content.IndexOf('\n', StringComparison.Ordinal);
        Match page = PageLine.Match(end < 0 ? content : content[..end]);
        if (!page.Success || !ArtifactId.TryParse(page.Groups["id"].Value, out artifact)
            || !long.TryParse(page.Groups["from"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long from)
            || !long.TryParse(page.Groups["to"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long to)
            || !long.TryParse(page.Groups["total"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long total)
            || to < from || to > total)
        {
            return false;
        }

        range = new PageRange(from, to - from, total);
        return true;
    }

    private static string Hex(Sha256Digest digest) => Convert.ToHexStringLower(digest.ToArray());
}
