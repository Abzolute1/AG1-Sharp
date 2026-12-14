using System.IO.Pipes;
using Ag1.Security.Windows.Ipc;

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
}
