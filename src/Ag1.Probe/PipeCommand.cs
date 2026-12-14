using System.CommandLine;
using System.Globalization;
using System.IO.Pipes;

namespace Ag1.Probe;

/// <summary>
/// <c>pipe</c>: creates a named pipe server under the global name <c>\\.\pipe\ag1s-probe-&lt;pid&gt;</c> and under the
/// container's own <c>\\.\pipe\LOCAL\ag1s-probe-&lt;pid&gt;</c>, as build servers, test hosts and child-process plumbing do
/// (audit 2026-12-02, W), and connects a client to each that was created. Prints <c>PIPE global create:&lt;0|hresult&gt;
/// connect:&lt;0|hresult|-&gt;</c> and the same for <c>local</c>. Exit code 0 when the global name was refused and the local
/// one worked (what Windows enforces on a container), 1 when the global name was created, 2 when the local one failed.
/// </summary>
internal static class PipeCommand
{
    private const int ConnectMs = 5_000;

    public static Command Create()
    {
        var command = new Command("pipe", "Create a named pipe under the global and the container's own name and report each answer.");
        command.SetAction(_ => Run());
        return command;
    }

    private static int Run()
    {
        string name = string.Create(CultureInfo.InvariantCulture, $"ag1s-probe-{Environment.ProcessId}");
        (int globalCreate, int? globalConnect) = Attempt(name);
        (int localCreate, int? localConnect) = Attempt(@"LOCAL\" + name);
        Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"PIPE global create:{globalCreate} connect:{Text(globalConnect)}"));
        Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"PIPE local create:{localCreate} connect:{Text(localConnect)}"));
        return globalCreate == 0 ? 1 : localCreate != 0 || localConnect != 0 ? 2 : 0;
    }

    private static string Text(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "-";

    /// <summary>
    /// The creation's result (0 or the error) and, when it was created, the connection's. A client connects to a listening
    /// instance before the server waits for it; the wait then returns at once.
    /// </summary>
    private static (int Create, int? Connect) Attempt(string name)
    {
        using NamedPipeServerStream? server = TryCreate(name, out int refused);
        if (server is null)
        {
            return (refused, null);
        }

        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut);
        try
        {
            client.Connect(ConnectMs);
            server.WaitForConnection();
            return (0, 0);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or TimeoutException)
        {
            return (0, error.HResult);
        }
    }

    private static NamedPipeServerStream? TryCreate(string name, out int error)
    {
        try
        {
            error = 0;
            return new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None);
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            error = refused.HResult;
            return null;
        }
    }
}
