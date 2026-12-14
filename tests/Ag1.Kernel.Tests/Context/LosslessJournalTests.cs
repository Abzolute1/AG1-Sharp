using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Design spec AC-4.25 end to end (CV-2, CV-3), through the whole kernel, a real journal and the blob store,
/// and not on the compiler alone. A session is run that uses every rung up to pruning. Then, for every request
/// it sent, the journal is walked as it stood when that request left: every message of the conversation is
/// read back from its stored bytes exactly as it was written; where the request showed it as written, the
/// bytes are the same; where a form stood in its place, the form is the stored form and what it refers to —
/// the artifact of a result, the artifact of a call's arguments — is read back and is the text of the
/// original; where the message had left the request, a marker of that request stands for it. The walk
/// accounts for every position of the request, and no request holds a tool call without its result or a
/// result without its call.
/// </summary>
/// <remarks>
/// That an unanswered call is never reduced is shown on the compiler (<c>Context.Pairs</c>): the kernel gives
/// every call of an answer a result before it compiles the next request, so no session can hold one.
/// </remarks>
public sealed class LosslessJournalTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task From_every_request_every_original_message_is_recovered_byte_for_byte_by_reading_stored_bytes()
    {
        await using KernelBench bench = await CrossBuildTests.WorkedAsync();
        SessionId id = await CrossBuildTests.RunAsync(bench);
        IReadOnlyList<ModelRequest> requests = bench.Model.Requests;
        var walk = new Walk(bench);
        var seen = new HashSet<Rung>();
        int request = 0;
        foreach (EventPayload payload in await bench.EventsAsync(id))
        {
            switch (payload)
            {
                case ContextRecorded recorded:
                    walk.Written.AddRange(recorded.Messages);
                    break;
                case ArtifactRecorded artifact:
                    walk.Artifacts[artifact.ArtifactId] = artifact;
                    break;
                case ContextRebased { Key: not null }:
                    walk.Reduced.Clear();
                    break;
                case ContextReduced reduced:
                    foreach (ReducedMessage entry in reduced.Entries)
                    {
                        walk.Reduced[entry.MessageSeq] = entry;
                        seen.Add(entry.Rung);
                    }

                    break;
                case ContextCompiled compiled:
                    await walk.CheckAsync(requests[request++], compiled);
                    break;
                default:
                    break;
            }
        }

        // The session was a hard one, and every request of it was walked.
        Assert.Equal(requests.Count, request);
        Assert.Superset(new HashSet<Rung> { Rung.ResultStub, Rung.PayloadStub, Rung.MetadataEvicted, Rung.RoundPruned }, seen);
        Assert.True(walk.Followed > 50, $"only {walk.Followed} references were followed");
        Assert.True(walk.Absent > 0, "no message ever left a request");
    }

    /// <summary>The journal as it stands at one point of a session's stream, and the checks made against one request.</summary>
    private sealed class Walk(KernelBench bench)
    {
        public List<RecordedMessage> Written { get; } = [];

        public Dictionary<long, ReducedMessage> Reduced { get; } = [];

        public Dictionary<ArtifactId, ArtifactRecorded> Artifacts { get; } = [];

        /// <summary>How many references from a form to an artifact were followed.</summary>
        public int Followed { get; private set; }

        /// <summary>How many times a message was found to have left a request.</summary>
        public int Absent { get; private set; }

        public async Task CheckAsync(ModelRequest sent, ContextCompiled compiled)
        {
            ModelMessage[] history = [.. sent.Messages.Take(sent.Messages.Count - 1)];
            int at = 0;
            for (int index = 0; index < Written.Count; index++)
            {
                long seq = index + 1;
                foreach (MarkerRecord marker in compiled.Parts!.Markers.Where(marker => marker.BeforeSeq == seq))
                {
                    Assert.Equal(marker.Digest, ModelCodec.MessageDigest(history[at++]));
                }

                // The original, as it was written: the stored bytes under the digest the journal recorded.
                ModelMessage original = (await RecordedHistory.ReadMessageAsync(bench.Writer.Blobs, Written[index].Digest, Ct)).Message;
                Assert.Equal(Written[index].Digest, ModelCodec.MessageDigest(original));
                if (!Reduced.TryGetValue(seq, out ReducedMessage? entry))
                {
                    Assert.True(RequestPrefix.SameBytes(original, history[at++]), $"request {compiled.Request} of turn {compiled.TurnId}: message {seq} is shown as written and is not the stored message");
                }
                else if (entry.StubDigest is { } form)
                {
                    ModelMessage shown = history[at++];
                    Assert.Equal(form, ModelCodec.MessageDigest(shown));
                    Assert.False(RequestPrefix.SameBytes(original, shown));
                    await FollowAsync(original, shown, entry);
                }
                else
                {
                    // It left the request. A marker of this request stands for what left; the original was read above.
                    Assert.NotEmpty(compiled.Parts.Markers);
                    Absent++;
                }
            }

            Assert.Equal(history.Length, at);
            Assert.Empty(Unpaired(sent));
        }

        /// <summary>Follows what a form refers to and compares it with the original it stands for.</summary>
        private async Task FollowAsync(ModelMessage original, ModelMessage shown, ReducedMessage entry)
        {
            if (original is ToolResultMessage result)
            {
                // The form of a result names its artifact, and the artifact is the text that stood in the original's envelope.
                ArtifactRecorded artifact = Artifacts[entry.ArtifactId!.Value];
                string text = Encoding.UTF8.GetString(await ArtifactContent.ReadAsync(bench.Writer.Blobs, artifact, Ct));
                Assert.Contains(text, result.Content, StringComparison.Ordinal);
                Assert.Contains(artifact.ArtifactId.ToString(), Assert.IsType<ToolResultMessage>(shown).Content, StringComparison.Ordinal);
                Followed++;
                return;
            }

            // A call whose arguments were taken out names the artifact that holds them as the model wrote them.
            AssistantMessage answer = Assert.IsType<AssistantMessage>(original);
            foreach (ToolCallBlock call in Assert.IsType<AssistantMessage>(shown).Blocks.OfType<ToolCallBlock>().Where(static call => call.Arguments.TryGetProperty("payloadArtifact", out _)))
            {
                ArtifactRecorded payload = Artifacts[ArtifactId.Parse(call.Arguments.GetProperty("payloadArtifact").GetString()!)];
                string arguments = Encoding.UTF8.GetString(await ArtifactContent.ReadAsync(bench.Writer.Blobs, payload, Ct));
                Assert.Equal(answer.Blocks.OfType<ToolCallBlock>().Single(written => string.Equals(written.Id, call.Id, StringComparison.Ordinal)).ArgumentsText, arguments);
                Followed++;
            }
        }

        /// <summary>The ids of tool calls without a result and of results without a call, in a request's history.</summary>
        private static IEnumerable<string> Unpaired(ModelRequest request)
        {
            string[] calls = [.. request.Messages.OfType<AssistantMessage>().SelectMany(static message => message.Blocks.OfType<ToolCallBlock>()).Select(static call => call.Id)];
            string[] results = [.. request.Messages.OfType<ToolResultMessage>().Select(static result => result.ToolCallId)];
            return calls.Except(results, StringComparer.Ordinal).Concat(results.Except(calls, StringComparer.Ordinal));
        }
    }
}
