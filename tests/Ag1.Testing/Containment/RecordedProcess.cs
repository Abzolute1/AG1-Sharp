using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;

namespace Ag1.Testing.Containment;

/// <summary>
/// A contained process that never existed: its output is what the script said, it has already ended, and what
/// the caller writes to its standard input is kept for the test to read.
/// </summary>
public sealed class RecordedProcess : IContainedProcess
{
    private const string ContainerSid = "S-1-15-2-1";

    private readonly MemoryStream _input = new();
    private readonly MemoryStream _output;
    private readonly MemoryStream _error;

    internal RecordedProcess(LaunchRequest request, ScriptedRun run, int pid)
    {
        Request = request;
        _output = new MemoryStream(Encoding.UTF8.GetBytes(run.Output), writable: false);
        _error = new MemoryStream(Encoding.UTF8.GetBytes(run.Error), writable: false);
        Receipt = new LaunchReceipt(
            pid,
            JobLimits.For(request.ResourceCaps ?? ResourceCaps.DefaultFor(request.Tier)),
            new TokenFacts(IsAppContainer: request.Tier != ContainmentTier.HostControl, request.Tier != ContainmentTier.HostControl ? ContainerSid : null, [], InJob: true, IsElevated: false),
            Sha256Digest.Compute(Encoding.UTF8.GetBytes(request.Executable)),
            request.Executable);
        Completion = Task.FromResult(new ContainedExit(run.ExitCode, run.TimedOut, PeakJobMemoryBytes: 0, TotalProcesses: 1));
    }

    /// <summary>The request this process was launched with.</summary>
    public LaunchRequest Request { get; }

    /// <summary>Whether the caller disposed the process.</summary>
    public bool Disposed { get; private set; }

    /// <summary>Everything the caller wrote to standard input so far, as text.</summary>
    public string WrittenInput => Encoding.UTF8.GetString(_input.ToArray());

    /// <inheritdoc />
    public LaunchReceipt Receipt { get; }

    /// <inheritdoc />
    public Stream StandardInput => _input;

    /// <inheritdoc />
    public Stream StandardOutput => _output;

    /// <inheritdoc />
    public Stream StandardError => _error;

    /// <inheritdoc />
    public Task<ContainedExit> Completion { get; }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}
