using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>
/// Puts every model request of a session together again from the journal and the blob store (design spec
/// §7.12.5 CV-8, §7.12.6 rule 5). The journal says which stored bytes each request consisted of — the head,
/// each message as written or the form in its place, the markers, the tail — and this reads exactly those
/// bytes. It words nothing and decides nothing: it is a selection of digests. A request put together this way
/// has the digest the journal recorded for it, on any build.
/// </summary>
internal static class ContextReplay
{
    private const int PageSize = 1_000;

    /// <summary>Every request of the session, in the order they were made.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.ContextReplayMismatch"/>: a request put together from the stored bytes does not have the digest the journal holds.</exception>
    public static async Task<IReadOnlyList<ReplayedRequest>> ReplayAsync(IJournalReader reader, IBlobStore blobs, SessionId sessionId, CancellationToken cancellationToken)
    {
        var written = new List<Sha256Digest>();
        var forms = new Dictionary<long, Sha256Digest?>();
        var summarised = new SummarisedMessages(forms);
        var requests = new List<ReplayedRequest>();
        StreamId stream = StreamId.ForSession(sessionId);
        var version = StreamVersion.Empty;
        while (true)
        {
            IReadOnlyList<JournalEvent> page = await reader.ReadStreamAsync(stream, version, PageSize, cancellationToken).ConfigureAwait(false);
            foreach (JournalEvent stored in page)
            {
                version = new StreamVersion(stored.StreamSeq);
                switch (EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload.Span))
                {
                    case ContextRecorded recorded:
                        written.AddRange(recorded.Messages.Select(static message => message.Digest));
                        break;
                    case ContextMigrated migrated:
                        // The boundary the journal names must be where the requests without recorded parts end.
                        if (requests.Count != migrated.Requests || requests.Exists(static request => request.Request is not null))
                        {
                            throw new Ag1Exception(ErrorCodes.ContextReplayMismatch, $"The replay boundary of session {sessionId} names {migrated.Requests} earlier requests; the journal holds {requests.Count}.");
                        }

                        break;
                    case CompactionActivated activated:
                        // The messages up to the cut project to nothing from here on; the summary marker stands for them (V2).
                        summarised.Activated(activated.CutSeq, activated.PinnedSeq);
                        break;
                    case ContextRebased { Key: not null }:
                        forms.Clear();
                        summarised.Rekeyed();
                        break;
                    case ContextReduced reduced:
                        foreach (ReducedMessage entry in reduced.Entries)
                        {
                            forms[entry.MessageSeq] = entry.StubDigest;
                            summarised.Reduced(entry.MessageSeq);
                        }

                        break;
                    case ContextCompiled compiled:
                        summarised.Compiled(compiled.Parts);
                        requests.Add(await RequestAsync(blobs, compiled, written, forms, cancellationToken).ConfigureAwait(false));
                        break;
                    default:
                        break;
                }
            }

            if (page.Count < PageSize)
            {
                return requests;
            }
        }
    }

    private static async Task<ReplayedRequest> RequestAsync(IBlobStore blobs, ContextCompiled compiled, List<Sha256Digest> written, Dictionary<long, Sha256Digest?> forms, CancellationToken cancellationToken)
    {
        if (compiled.Parts is not { } parts)
        {
            // Made before the conversation was recorded. It stands before the session's replay boundary.
            return written.Count == 0
                ? new ReplayedRequest(compiled.TurnId, compiled.Request, compiled.RequestDigest, Request: null)
                : throw new Ag1Exception(ErrorCodes.ContextReplayMismatch, $"Request {compiled.Request} of turn {compiled.TurnId} names no parts although its conversation is recorded.");
        }

        var digests = new List<Sha256Digest>(written.Count + parts.Markers.Count + 1);
        for (int index = 0; index < written.Count; index++)
        {
            long seq = index + 1;
            foreach (MarkerRecord marker in parts.Markers.Where(marker => marker.BeforeSeq == seq))
            {
                digests.Add(marker.Digest);
                if (marker.KeptSkills is { } skills)
                {
                    digests.Add(skills);
                }
            }

            if (!forms.TryGetValue(seq, out Sha256Digest? form))
            {
                digests.Add(written[index]);
            }
            else if (form is { } inPlace)
            {
                digests.Add(inPlace);
            }
        }

        digests.Add(parts.Tail);
        var messages = new List<ModelMessage>(digests.Count);
        foreach (Sha256Digest digest in digests)
        {
            messages.Add((await RecordedHistory.ReadMessageAsync(blobs, digest, cancellationToken).ConfigureAwait(false)).Message);
        }

        string system = Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(blobs, parts.System, cancellationToken).ConfigureAwait(false));
        IReadOnlyList<ToolDefinition> tools = ModelCodec.DecodeTools(await ReceiptStore.ReadAsync(blobs, parts.Tools, cancellationToken).ConfigureAwait(false));
        // The project's instructions as they were sent, from the blob store, never from the workspace as it is now (2026-12-10).
        string? instructions = parts.Instructions is { } project ? Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(blobs, project.Digest, cancellationToken).ConfigureAwait(false)) : null;
        var request = new ModelRequest(system, messages, tools, parts.MaxOutputTokens, parts.Effort, instructions);
        return ModelCodec.RequestDigest(request) == compiled.RequestDigest
            ? new ReplayedRequest(compiled.TurnId, compiled.Request, compiled.RequestDigest, request)
            : throw new Ag1Exception(ErrorCodes.ContextReplayMismatch, $"Request {compiled.Request} of turn {compiled.TurnId} cannot be put together from what the journal names: the stored bytes give another digest.");
    }
}
