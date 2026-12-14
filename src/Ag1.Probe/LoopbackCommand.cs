using System.CommandLine;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Ag1.Probe;

/// <summary>
/// <c>loopback</c>: listens on <c>127.0.0.1</c> and connects to itself, first from the same process and then from a child
/// copy of the probe (<c>loopback --connect &lt;port&gt;</c>), which shares the container. Whether two processes of one
/// container reach each other over loopback decides whether VSTest's test host and a dev server can work in it at all
/// (audit 2026-12-02, W). Prints <c>LOOPBACK listen:&lt;0|error&gt; same-process:&lt;0|error&gt; child:&lt;0|error&gt;</c>;
/// exit code 0 when both connections were accepted, 1 when either was refused, 2 when nothing could listen.
/// </summary>
internal static class LoopbackCommand
{
    private const int WaitMs = 10_000;

    public static Command Create()
    {
        var connect = new Option<int?>("--connect") { Description = "Connect to this port on 127.0.0.1 and exit (what the child does)." };
        var command = new Command("loopback", "Listen on 127.0.0.1 and connect to it from this process and from a child.");
        command.Options.Add(connect);
        command.SetAction((parseResult, cancellationToken) => parseResult.GetValue(connect) is { } port ? ConnectAsync(port, cancellationToken) : RunAsync(cancellationToken));
        return command;
    }

    private static async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(4);
        }
        catch (SocketException error)
        {
            await Console.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"LOOPBACK listen:{error.ErrorCode} same-process:- child:-")).ConfigureAwait(false);
            return 2;
        }

        int port = ((IPEndPoint)listener.LocalEndPoint!).Port;
        int same = await AcceptAsync(listener, () => ConnectAsync(port, cancellationToken), cancellationToken).ConfigureAwait(false);
        int child = await AcceptAsync(listener, () => Task.FromResult(Child(port)), cancellationToken).ConfigureAwait(false);
        await Console.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"LOOPBACK listen:0 same-process:{same} child:{child}")).ConfigureAwait(false);
        return same == 0 && child == 0 ? 0 : 1;
    }

    private static int Child(int port)
    {
        using ChildProcess? started = ChildProcess.Start(string.Create(CultureInfo.InvariantCulture, $"\"{ChildProcess.OwnPath}\" loopback --connect {port}"), default, out int error);
        return started is null ? error : started.WaitForExit(WaitMs) ?? -1;
    }

    /// <summary>Starts <paramref name="connect"/>, accepts one connection, and returns 0 when both happened, else the connector's error or -1.</summary>
    private static async Task<int> AcceptAsync(Socket listener, Func<Task<int>> connect, CancellationToken cancellationToken)
    {
        Task<Socket> accepted = listener.AcceptAsync(cancellationToken).AsTask();
        int connected = await connect().ConfigureAwait(false);
        if (connected != 0)
        {
            return connected;
        }

        try
        {
            using Socket socket = await accepted.WaitAsync(TimeSpan.FromMilliseconds(WaitMs), cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (TimeoutException)
        {
            return -1;
        }
    }

    private static async Task<int> ConnectAsync(int port, CancellationToken cancellationToken)
    {
        using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await client.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (SocketException error)
        {
            return error.ErrorCode;
        }
    }
}
