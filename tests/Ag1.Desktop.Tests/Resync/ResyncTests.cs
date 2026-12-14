using System.IO.Pipes;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.Resync;

/// <summary>
/// AC-6.07 end to end (plan revision 101, design notes C45): the desktop's own connection stops reading while a
/// turn streams three times what the Host keeps for a subscriber. The Host does not wait for it, and tells it to resync; once it
/// reads again, the conversation holds the journal's answer and nothing of the partial stream.
/// </summary>
public sealed class ResyncTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_desktop_that_stops_reading_is_told_to_resync_and_shows_the_journals_words_of_the_open_turn()
    {
        // The reply streams three times what the Host keeps for a subscriber, then the model asks to write and nobody answers: the
        // turn stays open, so only the resync can make the desktop show the whole answer instead of what reached it of the stream.
        const int Deltas = 3 * Subscription.TextCapacity;
        await using HostBench bench = await HostBench.StartAsync();
        Ag1.Domain.Containment.WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();

        // Locked down since the access levels of 2026-12-03: there the write is asked about, so the turn stays open on its question
        // (Standard writes in the folder unasked). The client answers the change of level, and leaves the write's question open.
        await owner.SetModeAsync("locked-down");
        List<ModelEvent> reply = [.. Enumerable.Range(0, Deltas).Select(static at => (ModelEvent)new TextDelta($"word{at} "))];
        reply.AddRange(ModelScript.Call(("w1", "write", """{"path":"notes.txt","content":"x","expectedSha256":"absent"}""")));
        string words = string.Concat(Enumerable.Range(0, Deltas).Select(static at => $"word{at} "));
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(reply, ModelScript.Say("Written.")));
        var connector = new ThrottledConnector(bench.Options.PipeName);
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(connector, ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct).WaitAsync(Bound, Ct);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, Ct);
        string id = TypedId.Format(session.SessionId);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, id, StringComparison.Ordinal));
        ConversationViewModel conversation = shell.Conversation!;

        // The desktop stops reading; the Host streams the reply all the same, and the turn waits on the write's question. Reading
        // resumes whatever happens, so that a failure here never leaves the desktop's connection stuck and the run waiting on it.
        connector.Stream!.Stop();
        try
        {
            Task<TurnResultBody> turn = owner.PromptAsync(session.SessionId, "Say a lot, then write.");
            await owner.WaitForAsync<ApprovalRequestedBody>(UiMethods.ApprovalRequested, static _ => true, turn).WaitAsync(Bound, Ct);
        }
        finally
        {
            connector.Stream.Resume();
        }

        // Told to resync, the desktop reads the journal again: the open turn holds the whole answer, and no partial stream is left.
        string told = "\"" + UiMethods.Resync + "\"";
        await InlineUi.UntilAsync(conversation, view => connector.Stream.Received.Contains(told, StringComparison.Ordinal) && ui.Read(() => Shows(view, words)), Ct).WaitAsync(Bound, Ct);
        Assert.Contains(told, connector.Stream.Received, StringComparison.Ordinal);
        Assert.True(ui.Read(() => conversation.Transcript.Open is { } open && Streamless(open)));
    }

    private static bool Shows(ConversationViewModel conversation, string words) =>
        conversation.Turns is [{ IsOpen: true, Answers: [{ } answer] }] && string.Equals(answer.Text.TrimEnd(), words.TrimEnd(), StringComparison.Ordinal)
        && conversation.Transcript.Blocks.OfType<AnswerBlock>().ToList() is [{ } shown] && string.Equals(shown.Document.ToString().TrimEnd(), words.TrimEnd(), StringComparison.Ordinal)
        && conversation.Transcript.Open is { } open && Streamless(open);

    /// <summary>No streamed text or thinking is left: what shows is the journal's words. A call the Host shows running stays followed.</summary>
    private static bool Streamless(TurnViewModel open) => open.Live.Entries.All(static entry => entry.Kind == LiveStream.EntryKind.Tools);

    /// <summary>Connects through a <see cref="ThrottledStream"/>, the one the test stops and resumes.</summary>
    private sealed class ThrottledConnector(string pipeName) : IHostConnector
    {
        public ThrottledStream? Stream { get; private set; }

        public async Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken)
        {
            var stream = new ThrottledStream(pipeName);
            try
            {
                await stream.ConnectAsync(cancellationToken);
                Stream = stream;
                return stream;
            }
            catch
            {
                await stream.DisposeAsync();
                throw;
            }
        }
    }

    /// <summary>A stream whose reads wait while it is stopped, and which keeps, as text, what it read.</summary>
    private sealed class ThrottledStream(string pipeName) : Stream
    {
        private readonly NamedPipeClientStream _inner = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        private readonly Lock _gate = new();
        private readonly StringBuilder _received = new();
        private TaskCompletionSource _open = Opened();

        public string Received
        {
            get
            {
                lock (_gate)
                {
                    return _received.ToString();
                }
            }
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public Task ConnectAsync(CancellationToken cancellationToken) => _inner.ConnectAsync(10_000, cancellationToken);

        public void Stop()
        {
            lock (_gate)
            {
                _open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        public void Resume()
        {
            lock (_gate)
            {
                _ = _open.TrySetResult();
            }
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Task open;
            lock (_gate)
            {
                open = _open.Task;
            }

            await open.WaitAsync(cancellationToken);
            int read = await _inner.ReadAsync(buffer, cancellationToken);
            lock (_gate)
            {
                _ = _received.Append(Encoding.UTF8.GetString(buffer.Span[..read]));
            }

            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => _inner.WriteAsync(buffer, cancellationToken);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => _inner.WriteAsync(buffer, offset, count, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

        public override void Flush() => _inner.Flush();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override async ValueTask DisposeAsync()
        {
            // A read waiting while the stream is stopped goes on to the closed pipe and ends, rather than waiting for ever.
            Resume();
            await _inner.DisposeAsync();
            await base.DisposeAsync();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Resume();
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private static TaskCompletionSource Opened()
        {
            var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            open.SetResult();
            return open;
        }
    }
}
