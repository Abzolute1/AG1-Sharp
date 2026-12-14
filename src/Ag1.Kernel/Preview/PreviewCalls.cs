using System.Buffers;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Preview;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Preview;

/// <summary>
/// <c>preview</c>, run by the Kernel over the session's preview port (design spec P9.0, plan revision 167). Each action is one
/// operation, a read: it changes nothing of the workspace, and every level runs it unasked. What the page said comes back as the tool's
/// result, enveloped as every tool's is, and taints the session under the page's origin as a fetched page does (P9.3 rule 1). Each request
/// of the page the pane refused since the last action is journaled in this operation as an <c>egress.requested</c> closed by
/// <c>egress.denied</c> (rules 6 and 7).
/// </summary>
internal sealed class PreviewCalls(ExecutionScope scope)
{
    /// <summary>What a call is told when the session has no preview: the desktop app went away, or was never there.</summary>
    public const string NoDesktop = "The preview needs the AG1 Sharp desktop app, and it is not open, so nothing was opened. Ask the user to open the app if you need to see the page.";

    private const string Source = "preview";

    /// <summary>Runs one action and makes its events: the refused requests, then the taint of a page that was read.</summary>
    public async Task<KernelPlan> RunAsync(OperationRecord operation, JsonElement arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        IPreview preview = scope.Ports.Preview ?? throw new ToolException(ErrorCodes.PreviewUnavailable, NoDesktop);
        bool full = arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("full", out JsonElement whole) && whole.ValueKind == JsonValueKind.True;
        var order = new PreviewOrder(Text(arguments, "action") ?? string.Empty, Text(arguments, "target"), Text(arguments, "code"), Text(arguments, "frame"), full);
        PreviewAnswer answer;
        try
        {
            answer = await preview.RunAsync(order, cancellationToken).ConfigureAwait(false);
        }
        catch (Ag1Exception failed) when (failed is not ToolException)
        {
            // Whatever the Host could not do is the call's plain failure, never a fault of the session.
            throw new ToolException(failed.Code, failed.Message, failed);
        }

        List<EventPayload> events = await RefusedAsync(scope, operation, answer.Blocked).ConfigureAwait(false);
        if (answer.Origin is { } origin && EgressDestination.OriginOf(origin) is { } read)
        {
            // The page's words are untrusted, its console's and its script's result too (P9.3 rule 1): the session is tainted as by a page fetched.
            events.Add(new SessionTainted(EgressLedger.WebSourcePrefix + read, operation.Id));
        }

        return new KernelPlan(events, Data(answer.Text, answer.Picture));
    }

    /// <summary>
    /// The picture a <c>preview</c> receipt names, as the image its result carries (plan revision 183, row D-P8-106); none for a receipt
    /// without one or one that does not name it whole. The bytes stay in the blob store; the Host fills them as a request leaves.
    /// </summary>
    public static IReadOnlyList<ImagePart> ImagesOf(ToolReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (receipt.Error is not null || receipt.Data.ValueKind != JsonValueKind.Object || !receipt.Data.TryGetProperty(PictureMember, out JsonElement picture)
            || Text(picture, "name") is not { } name || Text(picture, "mediaType") is not ("image/png" or "image/jpeg") || Text(picture, "sha256") is not { } hex
            || !Sha256Digest.TryParse(hex, out Sha256Digest digest) || Number(picture, "width") is not { } width || Number(picture, "height") is not { } height)
        {
            return [];
        }

        return [new ImagePart(name, Text(picture, "mediaType")!, digest, width, height)];
    }

    private const string PictureMember = "picture";

    /// <summary>
    /// Each request of the page the pane refused since the last action, as the operation's <c>egress.requested</c> closed by
    /// <c>egress.denied</c> (P9.3 rules 6 and 7); a refusal the journal does not know, or an address it cannot read, is left out.
    /// </summary>
    internal static async Task<List<EventPayload>> RefusedAsync(ExecutionScope scope, OperationRecord operation, IReadOnlyList<PreviewBlocked> refused)
    {
        var events = new List<EventPayload>();
        int seq = 0;
        foreach (PreviewBlocked blocked in refused.Take(PreviewAnswer.MaxBlocked))
        {
            if (!EgressDestination.TryParse(blocked.Location, out EgressDestination destination) || !PreviewReasons.All.Contains(blocked.Reason, StringComparer.Ordinal))
            {
                continue;
            }

            Domain.Ports.BlobReference url = await ReceiptStore.StoreAsync(scope.Ports.Blobs, Encoding.UTF8.GetBytes(blocked.Location)).ConfigureAwait(false);
            seq++;

            // The journal knows three methods; any but GET and HEAD sends something, and is recorded as POST.
            string method = blocked.Method.ToUpperInvariant() is "GET" or "HEAD" ? blocked.Method.ToUpperInvariant() : "POST";
            events.Add(new EgressRequested(operation.Id, seq, method, destination.Origin, url.Digest, 0));
            events.Add(new EgressDenied(operation.Id, seq, blocked.Reason, blocked.Address is { Length: > 0 } address ? address : null));
        }

        return events;
    }

    private static JsonElement Data(string text, PreviewPicture? picture)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("source", Source);
            writer.WriteString("text", text);
            if (picture is not null)
            {
                writer.WriteStartObject(PictureMember);
                writer.WriteString("name", picture.Name);
                writer.WriteString("mediaType", picture.MediaType);
                writer.WriteString("sha256", picture.Digest.ToString());
                writer.WriteNumber("width", picture.Width);
                writer.WriteNumber("height", picture.Height);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    private static int? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) && number is > 0 and <= ImageLimits.MaxSide ? number : null;

    private static string? Text(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
