using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// What a launch does when Windows answers <c>ERROR_NO_SYSTEM_RESOURCES</c> (1450) while it creates the containers' desktop or a
/// contained process.
/// <para>
/// Measured 2026-12-03 on the owner's PC (about 640 processes, <c>SharedSection=1024,20480,768</c>): the answer did not come from
/// the desktop. 4,948 desktops coexisted in the session at 768 KB, 1 MB and 4 MB of heap alike (the stop was error 8, a count,
/// not the heap pool), and one 768 KB desktop ran 600 console tools, 300 Node processes or 400 processes with a window at once.
/// It came from the session's table of AppContainers: Windows keeps one entry per distinct AppContainer for the life of the sign-in,
/// long after the container's last process and its profile are gone. With 2,238 entries (2,218 of containers whose profile was
/// deleted, from two weeks of test runs that make a new container per test workspace) every process in a new AppContainer failed
/// with 1450 on any desktop, the user's <c>WinSta0\Default</c> and an inherited one included, while a process in a container that
/// already had an entry started on every desktop. Signing out of Windows or restarting it empties the table.
/// </para>
/// <para>
/// So a process refused with 1450 in a container that has no entry in the table (<see cref="Profiles.AppContainerTable.HasEntry"/>)
/// fails at once with <see cref="ErrorCodes.ContainmentNoRoomForNewSandbox"/>: a few seconds' wait does not get past a full table
/// (an entry went once in an evening of measuring), signing out does. Any other 1450 is retried a little (another program's container may be ending), then fails with
/// <see cref="ErrorCodes.ContainmentResourcesExhausted"/>. Both have words a user can act on. A launch never falls back to the
/// user's own desktop or to no container: that would undo the screen protection and the containment the launch was refused for lacking.
/// </para>
/// </summary>
internal static class SystemResources
{
    /// <summary><c>ERROR_NO_SYSTEM_RESOURCES</c>.</summary>
    public const int NoSystemResources = 1450;

    /// <summary>
    /// Whether Windows refused a process with <paramref name="error"/> because its table of sandboxes has no room: 1450 for a
    /// container (<paramref name="containerSid"/>) that has no entry yet, as <paramref name="hasEntry"/> tells.
    /// </summary>
    public static bool IsTableFull(int error, string? containerSid, Func<string, bool?> hasEntry) =>
        error == NoSystemResources && containerSid is not null && hasEntry(containerSid) == false;

    /// <summary>The failure for a sandbox that Windows has no room to start in this sign-in, in words a user can act on.</summary>
    public static ContainmentException NoRoomForNewSandbox(string function) =>
        new(
            ErrorCodes.ContainmentNoRoomForNewSandbox,
            string.Create(
                CultureInfo.InvariantCulture,
                $"The sandbox for this folder could not start, so nothing was run. Windows has no room left for new sandboxes until you sign out of Windows and back in, or restart it; running the command again before then will not help. Folders you have already worked in since you signed in usually keep working. (Windows said: {function} failed with error {NoSystemResources}, not enough system resources.)"));

    /// <summary>The waits between attempts: three more tries over about three and a half seconds.</summary>
    public static readonly IReadOnlyList<TimeSpan> RetryDelays = [TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

    /// <summary>The failure of <paramref name="function"/> with <paramref name="error"/>: the plain one for 1450, the usual one otherwise.</summary>
    public static ContainmentException Failure(ErrorCode code, string function, int error) =>
        error == NoSystemResources ? Exhausted(function) : Win32.Failure(code, function, error);

    /// <summary>Whether a failure is the one a later attempt may get past.</summary>
    public static bool IsExhausted(ContainmentException failure) => failure.Code == ErrorCodes.ContainmentResourcesExhausted;

    /// <summary>The failure for 1450, in words a user can act on.</summary>
    public static ContainmentException Exhausted(string function) =>
        new(
            ErrorCodes.ContainmentResourcesExhausted,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Windows has no room left to start another sandboxed process, so nothing was run. Waiting a moment and trying again can help. If it keeps happening, closing other AG1 Sharp windows and other apps that use sandboxes helps, and signing out of Windows or restarting it clears it for certain. (Windows said: {function} failed with error {NoSystemResources}, not enough system resources.)"));
}
