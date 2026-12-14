using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using Ag1.Contracts.Ipc;

namespace Ag1.Gate.Steps;

/// <summary>
/// Design spec §10.6, "<c>ag1s-host</c> start to pipe listening: median ≤ 800 ms over 5 runs" (P8 brief step 1; plan revision
/// 122, design notes H1): the published Host started offline with a data directory of its own, timed from
/// the process's start to the first connection its pipe accepts, then ended with its tree.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static class HostStartMeasure
{
    /// <summary>The budget's limit on the median, in milliseconds.</summary>
    public const double MaxMedianMilliseconds = 800;

    private const int Runs = 5;
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(20);

    /// <summary>The median of <see cref="Runs"/> starts of <paramref name="host"/>, in milliseconds; a start that did not listen counts as infinite.</summary>
    public static async Task<double> MedianAsync(string host, CancellationToken cancellationToken)
    {
        double[] milliseconds = new double[Runs];
        for (int run = 0; run < Runs; run++)
        {
            milliseconds[run] = await OnceAsync(host, cancellationToken).ConfigureAwait(false);
        }

        Array.Sort(milliseconds);
        return milliseconds[Runs / 2];
    }

    private static async Task<double> OnceAsync(string host, CancellationToken cancellationToken)
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("ag1s-gate-host-");
        string data = Path.Combine(root.FullName, "data");
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        string pipe = HostEnvironment.Locate(identity.User!.Value, Path.GetTempPath(), data).PipeName;
        var start = new ProcessStartInfo(host)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment[HostEnvironment.DataDirectoryVariable] = data;
        start.Environment[HostEnvironment.OfflineVariable] = "1";
        start.Environment.Remove(HostEnvironment.ProviderVariable);
        long started = Stopwatch.GetTimestamp();
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("The Host did not start.");
        process.OutputDataReceived += static (_, _) => { };
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(ConnectLimit);
            await client.ConnectAsync(limit.Token).ConfigureAwait(false);
            return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return double.PositiveInfinity;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }

            try
            {
                root.Delete(recursive: true);
            }
            catch (IOException)
            {
                // A file the Host's tree still held: the temporary folder is left to the system.
            }
            catch (UnauthorizedAccessException)
            {
                // As above.
            }
        }
    }
}
