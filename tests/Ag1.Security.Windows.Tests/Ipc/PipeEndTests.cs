using System.IO.Pipes;
using Ag1.Security.Windows.Ipc;
using Windows.Win32;

namespace Ag1.Security.Windows.Tests.Ipc;

/// <summary>
/// 2026-12-11: the Host asks the pipe whether a client has closed its end, rather than waiting for its own read to end, so that its
/// status never says a closed desktop app's preview pane is attached. Here with a real pipe: there while the client holds it, gone the
/// moment the client's close returns, with a read still pending as the Host's always is.
/// </summary>
public sealed class PipeEndTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_client_is_there_until_its_close_returns_and_gone_at_once_after_it_while_a_read_waits()
    {
        string name = $"ag1s-test-pipe-end-{Environment.ProcessId}";
        using NamedPipeServerStream server = UserPipe.CreateServer(name, firstInstance: true);
        Task waiting = server.WaitForConnectionAsync(Ct);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(Ct);
        await waiting;
        Task<int> reading = server.ReadAsync(new byte[16], Ct).AsTask();

        Assert.False(PipeEnd.ClientClosed(server));
        await client.DisposeAsync();

        Assert.True(PipeEnd.ClientClosed(server));
        Assert.Equal(0, await reading.WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

    [Fact]
    public async Task Inspecting_a_busy_pipe_neither_consumes_its_header_nor_loses_the_disconnect()
    {
        string name = $"ag1s-test-buffered-{Environment.ProcessId}";
        using NamedPipeServerStream server = UserPipe.CreateServer(name, firstInstance: true);
        Task waiting = server.WaitForConnectionAsync(Ct);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(Ct);
        await waiting;
        byte[] sent = [4, 0, 0, 0, 0, 128, 255, 1];
        await client.WriteAsync(sent, Ct);

        byte[] head = new byte[4];
        Assert.True(PInvoke.PeekNamedPipe(server.SafePipeHandle, head, out uint read, out uint available, out _));
        Assert.Equal(4u, read);
        Assert.Equal((uint)sent.Length, available);
        Assert.Equal(sent[..4], head);
        Assert.False(PipeEnd.ClientClosed(server));
        Assert.True(PInvoke.PeekNamedPipe(server.SafePipeHandle, head));
        Assert.Equal(sent[..4], head);

        var received = new byte[sent.Length];
        await server.ReadExactlyAsync(received, Ct);
        Assert.Equal(sent, received);
        await client.DisposeAsync();
        Assert.True(PipeEnd.ClientClosed(server));
        await server.DisposeAsync();
        Assert.True(PipeEnd.ClientClosed(server));
    }

    [Fact]
    public async Task A_real_pipe_identifies_its_connected_process_and_rejects_a_second_first_instance()
    {
        string name = $"ag1s-pipe-identity-{Environment.ProcessId}";
        using NamedPipeServerStream server = UserPipe.CreateServer(name, firstInstance: true);
        Assert.Throws<IOException>(() => UserPipe.CreateServer(name, firstInstance: true));
        Task waiting = server.WaitForConnectionAsync(Ct);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(Ct);
        await waiting;

        PipeClient peer = Assert.IsType<PipeClient>(UserPipe.ClientOf(server));
        Assert.Equal(Environment.ProcessId, peer.ProcessId);
        Assert.Equal(Environment.ProcessPath, peer.ImagePath, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(UserPipe.CurrentSessionId(), peer.SessionId);
    }
}
