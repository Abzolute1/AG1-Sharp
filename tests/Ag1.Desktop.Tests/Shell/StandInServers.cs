using System.Diagnostics;
using System.Net.Sockets;
using System.Text;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// Stand-ins for a local model server, for the tests of what outlives the desktop: Windows PowerShell listening on a port of its own on
/// 127.0.0.1 (never 8080), and a launcher (cmd) that starts one when told to and exits, as Strata's does. Each says its process id and
/// port once it listens. Every process started here is ended by id when the tests are done, and nothing else is.
/// </summary>
internal sealed class StandInServers : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);
    private readonly List<Process> _started = [];

    private static string PowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>The listener's script, encoded for <c>-EncodedCommand</c> so that no shell quotes it.</summary>
    private static string Listen => Convert.ToBase64String(Encoding.Unicode.GetBytes(
        "$l=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0);$l.Start();[Console]::Out.WriteLine(\"$PID $($l.LocalEndpoint.Port)\");[Console]::Out.Flush();while($true){$l.AcceptTcpClient().Dispose()}"));

    /// <summary>A listener started straight away; its process, and its id and port once it listens.</summary>
    public async Task<(Process Process, int Port)> ListenerAsync(CancellationToken cancellationToken)
    {
        Process process = Start(PowerShell, "-NoProfile -NonInteractive -EncodedCommand " + Listen);
        (Process listening, int port) = await ReadyAsync(process, cancellationToken).ConfigureAwait(false);
        return (listening, port);
    }

    /// <summary>A launcher that waits for <see cref="GoAsync"/>, then starts a listener and exits.</summary>
    public Process Launcher() => Start(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c \"set /p go= & start \"\" /b \"" + PowerShell + "\" -NoProfile -NonInteractive -EncodedCommand " + Listen + "\"");

    /// <summary>Lets <paramref name="launcher"/> start its listener; the listener's process and port once it listens.</summary>
    public async Task<(Process Process, int Port)> GoAsync(Process launcher, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        await launcher.StandardInput.WriteLineAsync("go".AsMemory(), cancellationToken).ConfigureAwait(false);
        await launcher.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        return await ReadyAsync(launcher, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether something listens on <paramref name="port"/> of 127.0.0.1.</summary>
    public static async Task<bool> AnswersAsync(int port, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync("127.0.0.1", port, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>Whether <paramref name="process"/> ends within a minute.</summary>
    public static bool Ends(Process process) => process.WaitForExit(Patience);

    /// <summary>Ends, by id, every process started here that still runs.</summary>
    public void Dispose()
    {
        foreach (Process process in _started)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (InvalidOperationException)
            {
                // Ended meanwhile.
            }

            process.Dispose();
        }
    }

    private Process Start(string program, string arguments)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        Process process = Process.Start(start) ?? throw new InvalidOperationException(program + " did not start.");
        _started.Add(process);
        return process;
    }

    /// <summary>Reads "id port" from the listener's output; the listener's process, held from here on, and its port.</summary>
    private async Task<(Process Process, int Port)> ReadyAsync(Process writer, CancellationToken cancellationToken)
    {
        string line = await writer.StandardOutput.ReadLineAsync(cancellationToken).AsTask().WaitAsync(Patience, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The stand-in server ended before it listened.");
        string[] parts = line.Trim().Split(' ');
        int id = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
        int port = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
        Process listener = id == writer.Id ? writer : Process.GetProcessById(id);
        if (!ReferenceEquals(listener, writer))
        {
            _ = listener.Handle;
            _started.Add(listener);
        }

        return (listener, port);
    }
}
