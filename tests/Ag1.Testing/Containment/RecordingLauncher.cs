using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;

namespace Ag1.Testing.Containment;

/// <summary>
/// The deterministic stand-in for the containment launcher (design spec §5.4): it starts nothing, records
/// every request in order, and hands back a process that behaves as the test scripted it. A launch that has no
/// script succeeds with exit code 0 and no output.
/// </summary>
public sealed class RecordingLauncher : IContainmentLauncher
{
    private readonly Queue<object> _script = new();
    private readonly List<RecordedProcess> _launched = [];

    /// <summary>Every process handed out so far, in launch order; each carries its request.</summary>
    public IReadOnlyList<RecordedProcess> Launched => _launched;

    /// <summary>Makes the next launch that has no earlier script return a process that behaves like <paramref name="run"/>.</summary>
    public RecordingLauncher Then(ScriptedRun run)
    {
        _script.Enqueue(run);
        return this;
    }

    /// <summary>Makes the next launch that has no earlier script fail the way the real launcher fails closed.</summary>
    public RecordingLauncher ThenFail(ContainmentException failure)
    {
        _script.Enqueue(failure);
        return this;
    }

    /// <inheritdoc />
    public ValueTask<IContainedProcess> LaunchAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        object next = _script.Count > 0 ? _script.Dequeue() : new ScriptedRun();
        if (next is ContainmentException failure)
        {
            throw failure;
        }

        var process = new RecordedProcess(request, (ScriptedRun)next, pid: _launched.Count + 1);
        _launched.Add(process);
        return ValueTask.FromResult<IContainedProcess>(process);
    }
}
