using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Host.Logging;
using Ag1.Journal;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Host.Sandboxes;

/// <summary>
/// How much room Windows has left for new sandboxes in this sign-in (2026-12-03), for <c>host.status</c>, and the Host's launcher
/// with an eye on it: every launch of the Host goes through here (tool hosts, the grant's check, MCP servers), so a launch Windows
/// refuses for want of room is logged once with the figures, and the state is <see cref="HostSandboxStates.Full"/> from then on.
/// The count of the Host's own entries is taken from the containers of every workspace its journal ever granted.
/// </summary>
internal sealed class SandboxRoom(IContainmentLauncher inner, JournalReader reader, IContainerNames containers, HostLog log, TimeProvider time) : IContainmentLauncher
{
    /// <summary>How long a reading is kept before the table is read again.</summary>
    internal static readonly TimeSpan ReadingLifetime = TimeSpan.FromSeconds(15);

    private readonly Lock _gate = new();
    private SandboxTableReading? _reading;
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;
    private bool _refused;

    /// <summary>Reads the table; replaced by tests that stand in for Windows.</summary>
    internal Func<IEnumerable<string>, SandboxTableReading?> ReadTable { get; init; } = AppContainerTable.Read;

    /// <inheritdoc />
    public async ValueTask<IContainedProcess> LaunchAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await inner.LaunchAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (ContainmentException refused) when (refused.Code == ErrorCodes.ContainmentNoRoomForNewSandbox || refused.Code == ErrorCodes.ContainmentResourcesExhausted)
        {
            bool full = refused.Code == ErrorCodes.ContainmentNoRoomForNewSandbox;
            lock (_gate)
            {
                _refused |= full;
                _readAt = DateTimeOffset.MinValue;
            }

            SandboxTableReading? reading = null;
            try
            {
                reading = await ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Ag1Exception)
            {
                // The refusal is what the caller must hear; the figures are only for the log.
            }

            string figures = reading is null ? "Windows did not say how many have run" : string.Create(CultureInfo.InvariantCulture, $"{reading.Entries} have run in this sign-in, {reading.Own} of them AG1 Sharp's; about {AppContainerTable.MeasuredFull} filled the table when measured");
            log.Warn(
                "containment",
                full
                    ? $"Windows has no room for a new sandbox: the {request.Tier} container of workspace {request.WorkspaceId} could not start ({refused.Code.Value}); {figures}. Nothing ran. Signing out of Windows frees the table."
                    : $"Windows was out of resources when the {request.Tier} container of workspace {request.WorkspaceId} started ({refused.Code.Value}), after the launcher's retries; {figures}. Nothing ran.");
            throw;
        }
    }

    /// <summary>The state <c>host.status</c> reports.</summary>
    public async Task<HostSandboxesBody> StatusAsync(CancellationToken cancellationToken)
    {
        SandboxTableReading? reading = await ReadAsync(cancellationToken).ConfigureAwait(false);
        bool refused;
        lock (_gate)
        {
            refused = _refused;
        }

        return Describe(reading, refused);
    }

    /// <summary>What a reading, and whether a new sandbox was refused, mean for a person.</summary>
    internal static HostSandboxesBody Describe(SandboxTableReading? reading, bool refused)
    {
        if (refused)
        {
            return new HostSandboxesBody(HostSandboxStates.Full, reading?.Entries, reading?.Own, AppContainerTable.WarnAt, "Windows has no room left for new sandboxes, so a folder you have not worked in since you signed in to Windows cannot run commands. Signing out of Windows and back in, or restarting, frees the room.");
        }

        if (reading is { } read && read.Entries >= AppContainerTable.WarnAt)
        {
            return new HostSandboxesBody(
                HostSandboxStates.Many,
                read.Entries,
                read.Own,
                AppContainerTable.WarnAt,
                string.Create(CultureInfo.InvariantCulture, $"You have opened many folders since you last signed in to Windows: {read.Entries} sandboxes have run, {read.Own} of them for AG1 Sharp. Windows frees them only when you sign out, and when it runs out of room, new folders cannot run commands. Signing out of Windows and back in, or restarting, frees them."));
        }

        return new HostSandboxesBody(HostSandboxStates.Ok, reading?.Entries, reading?.Own, AppContainerTable.WarnAt);
    }

    private async Task<SandboxTableReading?> ReadAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        lock (_gate)
        {
            if (now - _readAt < ReadingLifetime)
            {
                return _reading;
            }
        }

        var own = new List<string>();
        foreach (WorkspaceGrant ever in (await reader.ListWorkspaceGrantsAsync(cancellationToken).ConfigureAwait(false)).Select(static row => row.ToGrant()))
        {
            own.AddRange(CapabilityNames.OwnedProfiles(ever.WorkspaceId, await containers.StemOfAsync(ever, cancellationToken).ConfigureAwait(false)));
        }

        SandboxTableReading? reading = ReadTable(own);
        lock (_gate)
        {
            _reading = reading;
            _readAt = now;
        }

        return reading;
    }
}
