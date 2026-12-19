using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ports;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// A Host of the test's own on the pipe its data directory names, answering every request from a script (the session view of
/// 2026-12-03): no journal, no workspace grant and no contained process behind it, so that the views of the session can be drawn
/// with tool calls, workers, context and questions exactly as the test says, on a machine where no sandbox can start. It speaks
/// the real protocol, and the app reaches it through the same linked install as the in-process Host (<see cref="LinkedInstall"/>).
/// A method with no answer is refused with an error, as an older Host refuses a method it does not know.
/// </summary>
internal sealed class ScriptedHost : IAsyncDisposable
{
    private readonly string _container;
    private readonly string _pipe;
    private readonly ConcurrentDictionary<string, Func<JsonElement?, JsonElement>> _answers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<FrameChannel, byte> _channels = new();
    private readonly List<Task> _serving = [];
    private readonly ConcurrentQueue<(string Method, JsonElement? Body)> _calls = new();
    private readonly CancellationTokenSource _life = new();
    private readonly Task _accepting;

    private ScriptedHost(string container)
    {
        _container = container;
        DataDirectory = Path.Combine(container, "data");
        Directory.CreateDirectory(DataDirectory);
        using var identity = WindowsIdentity.GetCurrent();
        (_, _pipe) = HostEnvironment.Locate(identity.User!.Value, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataDirectory);
        DesktopHost.Mark(DataDirectory, served: true);
        _accepting = Task.Run(AcceptAsync);
    }

    /// <summary>The data directory the app is given.</summary>
    public string DataDirectory { get; }

    /// <summary>The requests the app sent, in order, with their bodies.</summary>
    public IReadOnlyList<(string Method, JsonElement? Body)> Calls => [.. _calls];

    /// <summary>Starts a scripted Host on a data directory of its own, answering what <paramref name="scene"/> sets up.</summary>
    public static ScriptedHost Start(Action<ScriptedHost>? scene = null)
    {
        var host = new ScriptedHost(TestManifest.CreateFolder("ag1s-scripted-"));
        scene?.Invoke(host);
        return host;
    }

    /// <summary>Answers <paramref name="method"/> with what <paramref name="answer"/> makes of its request.</summary>
    public ScriptedHost Answer<TRequest, TResponse>(string method, Func<TRequest, TResponse> answer)
        where TRequest : class
        where TResponse : class
    {
        _answers[method] = body => IpcBody.Encode(answer(body is null ? null! : IpcBody.Decode<TRequest>(body)));
        return this;
    }

    /// <summary>Answers <paramref name="method"/> with <paramref name="response"/>, whatever it is asked.</summary>
    public ScriptedHost Answer<TResponse>(string method, TResponse response)
        where TResponse : class
    {
        JsonElement encoded = IpcBody.Encode(response);
        _answers[method] = _ => encoded;
        return this;
    }

    /// <summary>Whether the app sent <paramref name="method"/>.</summary>
    public bool WasCalled(string method) => _calls.Any(call => string.Equals(call.Method, method, StringComparison.Ordinal));

    /// <summary>Sends the event <paramref name="method"/> to every connected app.</summary>
    public async Task SendAsync<TBody>(string method, TBody body)
        where TBody : class
    {
        var envelope = new Envelope(EnvelopeKind.Event, 0, method, IpcBody.Encode(body));
        foreach (FrameChannel channel in _channels.Keys)
        {
            try
            {
                await channel.WriteAsync(envelope, CancellationToken.None);
            }
            catch (Exception gone) when (gone is IOException or ObjectDisposedException)
            {
                // That app has gone.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _life.CancelAsync();
        try
        {
            await _accepting;
        }
        catch (OperationCanceledException)
        {
            // Stopped while it waited for an app.
        }

        await Task.WhenAll(_serving);
        DesktopHost.Mark(DataDirectory, served: false);
        _life.Dispose();
        TestManifest.DeleteFolder(_container);
    }

    private async Task AcceptAsync()
    {
        while (!_life.IsCancellationRequested)
        {
            var server = new NamedPipeServerStream(_pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await server.WaitForConnectionAsync(_life.Token);
            }
            catch
            {
                await server.DisposeAsync();
                throw;
            }

            var channel = new FrameChannel(server, server);
            _channels.TryAdd(channel, 0);
            _serving.Add(ServeAsync(channel));
        }
    }

    private async Task ServeAsync(FrameChannel channel)
    {
        try
        {
            IRandomSource random = new CryptoRandomSource();
            _ = Handshake.ReadHello(await channel.ReadAsync(_life.Token) ?? throw new IOException("The app left during the handshake."));
            await channel.WriteAsync(Handshake.CreateHello(0, IpcProtocol.HostRole, "scripted-host", random), _life.Token);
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
                    : new Envelope(EnvelopeKind.Error, envelope.Id, method, IpcBody.Encode(new ErrorBody("AG1-IPC-404", $"The scripted Host has no answer to {method}.")));
                await channel.WriteAsync(answer, _life.Token);
            }
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException or FrameProtocolException)
        {
            // The app or the test ended the connection.
        }
        finally
        {
            _channels.TryRemove(channel, out _);
            await channel.DisposeAsync();
        }
    }
}
