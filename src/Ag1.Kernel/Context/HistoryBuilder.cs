using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Context;

/// <summary>
/// Rebuilds the branch of a session after a restart (design spec §7.12: the journal is the backing store).
/// The recorded conversation is read back from the blob store as it was written, and nothing of it is worded
/// again (CV-8). A message is recorded when it is produced, so there is normally nothing else. Two things can
/// be left over, and they are worded now, once, to be recorded with the next thing the session does: the
/// conversation of a session that was written before conversations were recorded (journal schema 3), and a
/// tool result whose operation settled just before the Host stopped. Neither was ever stored as a message.
/// </summary>
internal static class HistoryBuilder
{
    /// <summary>Fills <paramref name="assembler"/> with the session's conversation and returns the file-changing calls it saw.</summary>
    public static async Task<List<FileChangeCall>> RebuildAsync(SessionRecord record, ContextAssembler assembler, ToolResultResolver results, KernelPorts ports, IFormRenderer renderer, CancellationToken cancellationToken)
    {
        StoredConversation stored = await RecordedHistory.LoadAsync(record, ports.Blobs, cancellationToken).ConfigureAwait(false);
        assembler.Load(stored);
        var changes = new List<FileChangeCall>();
        int position = 0;
        int admitted = 0;
        foreach (TurnRecord turn in record.Turns)
        {
            if (++position > stored.Messages.Count)
            {
                assembler.AddPrompt(Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(ports.Blobs, turn.Prompt, cancellationToken).ConfigureAwait(false)));
            }

            for (int index = 0; index < Math.Max(turn.RequestsSent, turn.Responses.Count); index++)
            {
                // The tail the request sent, recorded before its answer from this build on (audit 2026-12-02, V1); an answer recorded
                // by an earlier build, or one never recorded, has none.
                if (index < turn.Responses.Count && position < stored.Messages.Count && stored.Messages[position].Message is TailMessage)
                {
                    position++;
                }

                // Request index + 1 left with everything that stood before its answer, its tail included.
                admitted = index < turn.RequestsSent ? position : admitted;
                if (index >= turn.Responses.Count)
                {
                    break;
                }

                AssistantMessage answer = ++position <= stored.Messages.Count
                    ? (AssistantMessage)stored.Messages[position - 1].Message
                    : await UnrecordedAnswerAsync(turn, index, assembler, ports, renderer, cancellationToken).ConfigureAwait(false);
                foreach (ToolCallBlock call in answer.Blocks.OfType<ToolCallBlock>())
                {
                    if (++position > stored.Messages.Count)
                    {
                        assembler.AddToolResult(call.Id, await UnrecordedResultAsync(record, position, turn, call, index + 1, results, ports, cancellationToken).ConfigureAwait(false));
                    }

                    if (ports.Catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _) && prepared.PreviewArgsCanonical is not null)
                    {
                        changes.Add(new FileChangeCall(turn.Id, call.Id, index + 1, prepared));
                    }
                }

                // An update is already in the loaded history. Count it after the whole batch,
                // even if the Host stopped before it sent the next request.
                if (record.Context.IsUpdate(position + 1L))
                {
                    position++;
                }
            }
        }

        assembler.Admit(admitted);
        return changes;
    }

    /// <summary>
    /// The answer of a response that was journaled before answers were recorded with their responses (journal
    /// schema 3): worded now, from its stored events, to be recorded with the session's next turn.
    /// </summary>
    private static async Task<AssistantMessage> UnrecordedAnswerAsync(TurnRecord turn, int index, ContextAssembler assembler, KernelPorts ports, IFormRenderer renderer, CancellationToken cancellationToken)
    {
        byte[] events = await ReceiptStore.ReadAsync(ports.Blobs, turn.Responses[index].Response, cancellationToken).ConfigureAwait(false);
        AssistantMessage answer = renderer.Answer(ModelCodec.DecodeEvents(events)).Message;
        assembler.AddAssistant(turn.Id, answer);
        return answer;
    }

    /// <summary>
    /// A tool result that was never recorded. When an artifact was already recorded for it, the text is the
    /// artifact's stored text, so the message and the artifact can never say different things.
    /// </summary>
    private static async Task<ToolResult> UnrecordedResultAsync(SessionRecord record, long seq, TurnRecord turn, ToolCallBlock call, int request, ToolResultResolver results, KernelPorts ports, CancellationToken cancellationToken)
    {
        ToolResult result = await results.ResolveAsync(turn.Id, call, request, cancellationToken).ConfigureAwait(false);
        return record.Artifacts(seq).FirstOrDefault(static artifact => artifact.Kind == ArtifactKind.Result) is { } artifact
            ? result with { Content = Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(ports.Blobs, artifact.Sha256, cancellationToken).ConfigureAwait(false)) }
            : result;
    }
}
