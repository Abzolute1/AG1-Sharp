using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>
/// Reads the recorded part of a conversation back from the blob store (design spec §7.12.5, CV-8). Every
/// message, every form that stands in a message's place and every marker is the stored bytes under the digest
/// the journal names, decoded. Nothing here words anything: no tool result is rendered, no envelope written,
/// no stub composed. What a model saw is what this returns, whatever build reads it.
/// </summary>
internal static class RecordedHistory
{
    public static async Task<StoredConversation> LoadAsync(SessionRecord record, IBlobStore blobs, CancellationToken cancellationToken)
    {
        var lines = new RestoredLines();
        var messages = new List<StoredMessage>(record.Messages.Count);
        foreach (RecordedMessage recorded in record.Messages)
        {
            (ModelMessage message, int bytes) = await ReadMessageAsync(blobs, recorded.Digest, cancellationToken, lines).ConfigureAwait(false);
            StoredForm? reduced = null;
            if (record.FormDigest(recorded.MessageSeq) is { } digest)
            {
                (ModelMessage form, int size) = await ReadMessageAsync(blobs, digest, cancellationToken).ConfigureAwait(false);
                reduced = new StoredForm(record.Ledger[recorded.MessageSeq], form, digest, size);
            }

            var artifacts = new List<StoredArtifact>();
            foreach (ArtifactRecorded artifact in record.Artifacts(recorded.MessageSeq))
            {
                // A result's text is read from the blob store only when it is not exactly the text inside the result's envelope (V12).
                string? text = artifact.Kind == ArtifactKind.Result && !(message is ToolResultMessage result && ArtifactLinker.Enveloped(result, artifact))
                    ? Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(blobs, artifact.Sha256, cancellationToken).ConfigureAwait(false))
                    : null;
                artifacts.Add(new StoredArtifact(artifact, text));
            }

            messages.Add(new StoredMessage(recorded.MessageSeq, message, recorded.Digest, bytes, reduced, artifacts));
        }

        var markers = new List<StoredMarker>(record.Markers.Count);
        foreach (MarkerRecord marker in record.Markers)
        {
            (ModelMessage message, int bytes) = await ReadMessageAsync(blobs, marker.Digest, cancellationToken).ConfigureAwait(false);
            markers.Add(new StoredMarker(marker, message, bytes));
        }

        return new StoredConversation(messages, markers) { Lines = lines };
    }

    /// <summary>The stored message under <paramref name="digest"/> and the size of its bytes.</summary>
    public static async Task<(ModelMessage Message, int Bytes)> ReadMessageAsync(IBlobStore blobs, Sha256Digest digest, CancellationToken cancellationToken, RestoredLines? lines = null)
    {
        byte[] bytes = await ReceiptStore.ReadAsync(blobs, digest, cancellationToken).ConfigureAwait(false);
        ModelMessage message = ModelCodec.DecodeMessage(bytes);
        lines?.Remember(message, bytes);
        return (message, bytes.Length);
    }
}
