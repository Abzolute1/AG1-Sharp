using Ag1.Domain.Containment;
using Ag1.Domain.Ports;

namespace Ag1.Host.Tests.ToolHosts.Support;

/// <summary>A launcher that starts nothing and hands out one <see cref="PipedProcess"/> per launch.</summary>
internal sealed class PipedLauncher : IContainmentLauncher
{
    private readonly Func<LaunchRequest, PipedProcess> _create;

    public PipedLauncher(Func<LaunchRequest, PipedProcess>? create = null) =>
        _create = create ?? (static request => new PipedProcess(request));

    /// <summary>The process of the last launch.</summary>
    public PipedProcess? Process { get; private set; }

    /// <inheritdoc />
    public ValueTask<IContainedProcess> LaunchAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        PipedProcess process = _create(request);
        Process = process;
        return ValueTask.FromResult<IContainedProcess>(process);
    }
}
