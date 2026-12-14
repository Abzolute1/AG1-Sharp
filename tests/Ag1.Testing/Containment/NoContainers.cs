using Ag1.Domain.Containment;
using Ag1.Domain.Ids;

namespace Ag1.Testing.Containment;

/// <summary>
/// The container names of a test's Host that must never start a container (2026-12-03): one that is refused at its start, or
/// that only reads. Asked for a stem, it fails the test instead of naming a container that would take an entry of Windows'
/// table; a test that grants uses <see cref="PooledContainers"/>.
/// </summary>
public sealed class NoContainers : IContainerNames
{
    private NoContainers()
    {
    }

    /// <summary>The one instance.</summary>
    public static NoContainers Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<string> StemOfAsync(WorkspaceId workspaceId, ulong volumeSerial, UInt128 fileId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException($"This test's Host was composed to start no container, yet workspace {workspaceId} asked for one; compose it with PooledContainers.");
}
