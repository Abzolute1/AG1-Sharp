using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Domain.Ports;

namespace Ag1.Desktop.Tests.Support;

/// <summary>
/// A connection to a Host of the test's own (the session view of 2026-12-03): it speaks the real protocol on a pipe of its own and
/// answers each request from the test's script, so a view model can be driven with no journal, no workspace grant and no contained
/// process. A request may be held open until the test answers it, as a turn's <c>prompt.send</c> is held while the turn runs. A method
/// with no answer is refused with an error, and so is one whose answer throws a <see cref="HostCallException"/>. Every request and its
/// body is kept, in order.
/// </summary>
internal sealed class ScriptedConnection : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Func<JsonElement?, Task<JsonElement>>> _answers = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<(string Method, JsonElement? Body)> _calls = new();
    private readonly CancellationTokenSource _life = new();
    private FrameChannel? _channel;

    private Action? _arrived;
    private Task _serving = Task.CompletedTask;

    private ScriptedConnection()
    {
    }

    /// <summary>What <see cref="Calls"/> holds for a request the client cancelled.</summary>
    public const string Cancelled = "(cancel)";

    /// <summary>The connection the view model under test is given.</summary>
    public HostConnection Connection { get; private set; } = null!;

    /// <summary>The requests the view model sent, in order.</summary>
    public IReadOnlyList<(string Method, JsonElement? Body)> Calls => [.. _calls];

    /// <summary>Opens a connection whose Host answers as <paramref name="script"/> sets up; <c>host.status</c> says owner unless scripted.</summary>
    public static async Task<ScriptedConnection> OpenAsync(Action<ScriptedConnection> script, Func<Envelope, ValueTask>? onEvent = null)
    {
        var scripted = new ScriptedConnection();
        scripted.Answer(UiMethods.HostStatus, new HostStatusBody("scripted", Environment.ProcessId, IpcProtocol.OwnerRole, 1, 1, 1, Offline: true));
        script(scripted);
        string name = "ag1s-scripted-" + new UuidV7IdSource(TimeProvider.System).Next().ToString("x", System.Globalization.CultureInfo.InvariantCulture);
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        Task accepted = server.WaitForConnectionAsync(scripted._life.Token);
        await client.ConnectAsync(10_000, scripted._life.Token);
        await accepted;
        scripted._channel = new FrameChannel(server, server);
        scripted._serving = Task.Run(scripted.ServeAsync);
        scripted.Connection = await HostConnection.OpenAsync(client, IpcProtocol.OwnerRole, "test", onEvent ?? (static _ => ValueTask.CompletedTask), scripted._life.Token);
        return scripted;
    }

    /// <summary>Answers <paramref name="method"/> with <paramref name="response"/>.</summary>
    public ScriptedConnection Answer<TResponse>(string method, TResponse response)
        where TResponse : class
    {
        JsonElement encoded = IpcBody.Encode(response);
        _answers[method] = _ => Task.FromResult(encoded);
        return this;
    }

    /// <summary>Answers <paramref name="method"/> with what <paramref name="answer"/> makes of its request, when it completes.</summary>
    public ScriptedConnection Answer<TRequest, TResponse>(string method, Func<TRequest, Task<TResponse>> answer)
        where TRequest : class
        where TResponse : class
    {
        _answers[method] = async body => IpcBody.Encode(await answer(IpcBody.Decode<TRequest>(body)));
        return this;
    }

    /// <summary>Completes once the view model has sent <paramref name="method"/> <paramref name="times"/> times, checked on each request.</summary>
    public async Task UntilAsync(string method, int times)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (Count(method) >= times)
            {
                reached.TrySetResult();
            }
        }

        _arrived += Check;
        try
        {
            Check();
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }
        finally
        {
            _arrived -= Check;
        }
    }

    /// <summary>How many times the view model sent <paramref name="method"/>.</summary>
    public int Count(string method) => _calls.Count(call => string.Equals(call.Method, method, StringComparison.Ordinal));

    /// <summary>The bodies of every <paramref name="method"/> sent, decoded.</summary>
    public IReadOnlyList<T> Bodies<T>(string method)
        where T : class =>
        [.. _calls.Where(call => string.Equals(call.Method, method, StringComparison.Ordinal)).Select(static call => IpcBody.Decode<T>(call.Body))];

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
        await _life.CancelAsync();
        if (_channel is { } channel)
        {
            await channel.DisposeAsync();
        }

        try
        {
            await _serving;
        }
        catch (OperationCanceledException)
        {
            // Closed while it served.
        }

        _life.Dispose();
    }

    private async Task ServeAsync()
    {
        FrameChannel channel = _channel!;
        try
        {
            IRandomSource random = new CryptoRandomSource();
            _ = Handshake.ReadHello(await channel.ReadAsync(_life.Token) ?? throw new IOException("The client left during the handshake."));
            await channel.WriteAsync(Handshake.CreateHello(0, IpcProtocol.HostRole, "scripted", random), _life.Token);
            await channel.WriteAsync(Handshake.CreateHelloAck(0, IpcProtocol.Version, random), _life.Token);
            while (await channel.ReadAsync(_life.Token) is { } envelope)
            {
                if (envelope.Kind == EnvelopeKind.Cancel)
                {
                    _calls.Enqueue((Cancelled, null));
                    _arrived?.Invoke();
                    continue;
                }

                if (envelope.Kind != EnvelopeKind.Request || envelope.Method is not { } method)
                {
                    continue;
                }

                _calls.Enqueue((method, envelope.Body));
                _arrived?.Invoke();
                _ = Task.Run(() => AnswerAsync(channel, envelope, method));
            }
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException or FrameProtocolException)
        {
            // The client or the test ended the connection.
        }
    }

    private async Task AnswerAsync(FrameChannel channel, Envelope envelope, string method)
    {
        Envelope answer;
        try
        {
            answer = _answers.TryGetValue(method, out Func<JsonElement?, Task<JsonElement>>? make)
                ? new Envelope(EnvelopeKind.Response, envelope.Id, method, await make(envelope.Body))
                : new Envelope(EnvelopeKind.Error, envelope.Id, method, IpcBody.Encode(new ErrorBody("AG1-IPC-404", $"No answer to {method}.")));
        }
        catch (HostCallException refused)
        {
            // A refusal the script gives, as the Host gives one: its code and its words.
            answer = new Envelope(EnvelopeKind.Error, envelope.Id, method, IpcBody.Encode(new ErrorBody(refused.Code, refused.Message)));
        }
        try
        {
            await channel.WriteAsync(answer, CancellationToken.None);
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException)
        {
            // The client has gone.
        }
    }
}
