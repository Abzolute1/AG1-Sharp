using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using Ag1.Cli.Hosting;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ports;

namespace Ag1.Cli.Tests.Support;

/// <summary>
/// A Host of the test's own for the client under test (the GitHub commands of 2026-12-03): each time the client connects it is given a
/// pipe of its own, on which this end speaks the real protocol and answers each request from the test's canned answers. No data folder,
/// no vault and nothing on GitHub behind it, so a status can be connected, installed on two accounts and renewing exactly as the test
/// says. A method with no answer is refused with an error; every request and its body is kept, in order.
/// </summary>
internal sealed class CannedHost : IHostConnector, IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Func<JsonElement?, JsonElement>> _answers = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<(string Method, JsonElement? Body)> _calls = new();
    private readonly ConcurrentBag<Stream> _streams = [];
    private readonly ConcurrentBag<Task> _serving = [];
    private readonly CancellationTokenSource _life = new();
    private readonly UuidV7IdSource _names = new(TimeProvider.System);

    public CannedHost() =>
        Answer(UiMethods.HostStatus, new HostStatusBody("canned", Environment.ProcessId, IpcProtocol.OwnerRole, 1, 1, 1, Offline: true));

    /// <summary>The requests the client sent, in order, the opening <c>host.status</c> of each connection left out.</summary>
    public IReadOnlyList<(string Method, JsonElement? Body)> Calls => [.. _calls.Where(static call => !string.Equals(call.Method, UiMethods.HostStatus, StringComparison.Ordinal))];

    /// <summary>Answers <paramref name="method"/> with <paramref name="response"/>, whatever it is asked.</summary>
    public CannedHost Answer<TResponse>(string method, TResponse response)
        where TResponse : class
    {
        JsonElement encoded = IpcBody.Encode(response);
        _answers[method] = _ => encoded;
        return this;
    }

    /// <summary>Answers <paramref name="method"/> with what <paramref name="answer"/> makes of its request.</summary>
    public CannedHost Answer<TRequest, TResponse>(string method, Func<TRequest, TResponse> answer)
        where TRequest : class
        where TResponse : class
    {
        _answers[method] = body => IpcBody.Encode(answer(IpcBody.Decode<TRequest>(body)));
        return this;
    }

    /// <summary>The bodies of every <paramref name="method"/> sent, decoded.</summary>
    public IReadOnlyList<T> Bodies<T>(string method)
        where T : class =>
        [.. _calls.Where(call => string.Equals(call.Method, method, StringComparison.Ordinal)).Select(static call => IpcBody.Decode<T>(call.Body))];

    public async Task<Stream?> ConnectAsync(bool start, CancellationToken cancellationToken)
    {
        string name = "ag1s-canned-" + _names.Next().ToString("x", System.Globalization.CultureInfo.InvariantCulture);
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        _streams.Add(server);
        _streams.Add(client);
        Task accepted = server.WaitForConnectionAsync(cancellationToken);
        await client.ConnectAsync(10_000, cancellationToken);
        await accepted;
        _serving.Add(Task.Run(() => ServeAsync(new FrameChannel(server, server)), CancellationToken.None));
        return client;
    }

    public async ValueTask DisposeAsync()
    {
        await _life.CancelAsync();
        foreach (Stream stream in _streams)
        {
            await stream.DisposeAsync();
        }

        await Task.WhenAll(_serving);
        _life.Dispose();
    }

    private async Task ServeAsync(FrameChannel channel)
    {
        try
        {
            IRandomSource random = new CryptoRandomSource();
            _ = Handshake.ReadHello(await channel.ReadAsync(_life.Token) ?? throw new IOException("The client left during the handshake."));
            await channel.WriteAsync(Handshake.CreateHello(0, IpcProtocol.HostRole, "canned", random), _life.Token);
            await channel.WriteAsync(Handshake.CreateHelloAck(0, IpcProtocol.Version, random), _life.Token);
            while (await channel.ReadAsync(_life.Token) is { } envelope)
            {
                if (envelope.Kind != EnvelopeKind.Request || envelope.Method is not { } method)
                {
                    continue;
                }

                _calls.Enqueue((method, envelope.Body));
                Envelope answer = _answers.TryGetValue(method, out Func<JsonElement?, JsonElement>? make)
                    ? new Envelope(EnvelopeKind.Response, envelope.Id, method, make(envelope.Body))
                    : new Envelope(EnvelopeKind.Error, envelope.Id, method, IpcBody.Encode(new ErrorBody("AG1-IPC-404", $"The canned Host has no answer to {method}.")));
                await channel.WriteAsync(answer, _life.Token);
            }
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException or FrameProtocolException)
        {
            // The client or the test ended the connection.
        }
    }
}
