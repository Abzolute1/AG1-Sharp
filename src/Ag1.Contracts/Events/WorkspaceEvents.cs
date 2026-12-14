using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

/// <summary>
/// <c>workspace.granted</c>: a directory became a workspace. The workspace is the one whose stream carries the
/// event. The stored descriptor is what a revoke must restore, byte for byte. Since audit 2026-12-02 (C7) a grant is
/// journaled twice: <see cref="Stage"/> <c>pending</c> before the access list is changed, and <c>verified</c> with the same
/// fields once the grant was proven from inside a container. A grant whose last record is <c>pending</c> was never proven
/// and is rolled back when the Host starts. A record without a stage, written before, is a grant in force.
/// </summary>
/// <param name="RootPath">The final path of the root directory.</param>
/// <param name="VolumeSerial">The volume serial number as 16 lowercase hex digits.</param>
/// <param name="FileId">The 128-bit file id of the root as 32 lowercase hex digits.</param>
/// <param name="ReadSid">The capability SID granted read: list and traverse on directories, read without execute on files (audit 2026-12-02, C10).</param>
/// <param name="WriteSid">The capability SID granted modify.</param>
/// <param name="ProfileName">The AppContainer profile name.</param>
/// <param name="PreGrantSddl">The root's security descriptor before the grant.</param>
/// <param name="Stage"><c>pending</c> or <c>verified</c> (audit 2026-12-02, C7); absent in records written before.</param>
/// <param name="TraverseFolders">
/// The folders above the root that hold the traverse capability's entry for this grant (audit 2026-12-02, W); absent in
/// records written before.
/// </param>
/// <param name="HardLinkedFiles">
/// How many files below the root have more than one name and got a deny entry for the write capability (audit 2026-12-02,
/// C3); absent in records written before.
/// </param>
public sealed record WorkspaceGranted(
    string RootPath,
    string VolumeSerial,
    string FileId,
    string ReadSid,
    string WriteSid,
    string ProfileName,
    string PreGrantSddl,
    string? Stage = null,
    IReadOnlyList<string>? TraverseFolders = null,
    int? HardLinkedFiles = null) : EventPayload
{
    /// <summary>The stage of a grant journaled before its access list is changed.</summary>
    public const string Pending = "pending";

    /// <summary>The stage of a grant proven from inside a container.</summary>
    public const string Verified = "verified";

    /// <summary>Value equality, including the folder list element by element.</summary>
    public bool Equals(WorkspaceGranted? other) =>
        other is not null
        && string.Equals(RootPath, other.RootPath, StringComparison.Ordinal)
        && string.Equals(VolumeSerial, other.VolumeSerial, StringComparison.Ordinal)
        && string.Equals(FileId, other.FileId, StringComparison.Ordinal)
        && string.Equals(ReadSid, other.ReadSid, StringComparison.Ordinal)
        && string.Equals(WriteSid, other.WriteSid, StringComparison.Ordinal)
        && string.Equals(ProfileName, other.ProfileName, StringComparison.Ordinal)
        && string.Equals(PreGrantSddl, other.PreGrantSddl, StringComparison.Ordinal)
        && string.Equals(Stage, other.Stage, StringComparison.Ordinal)
        && FolderLists.Same(TraverseFolders, other.TraverseFolders)
        && HardLinkedFiles == other.HardLinkedFiles;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(RootPath, FileId, ReadSid, WriteSid, Stage);
}

/// <summary><c>workspace.revoked</c>: the grant of the stream's workspace was removed.</summary>
public sealed record WorkspaceRevoked : EventPayload;

/// <summary><c>toolchain.granted</c>: a directory outside every workspace became readable to contained processes.</summary>
/// <param name="Path">The final path of the directory.</param>
/// <param name="CapabilitySid">The toolchain capability SID.</param>
/// <param name="PreGrantSddl">The directory's security descriptor before the grant.</param>
/// <param name="TraverseFolders">
/// The folders above the directory that hold the traverse capability's entry for this grant (audit 2026-12-02, W); absent
/// in records written before.
/// </param>
public sealed record ToolchainGranted(string Path, string CapabilitySid, string PreGrantSddl, IReadOnlyList<string>? TraverseFolders = null) : EventPayload
{
    /// <summary>Value equality, including the folder list element by element.</summary>
    public bool Equals(ToolchainGranted? other) =>
        other is not null
        && string.Equals(Path, other.Path, StringComparison.Ordinal)
        && string.Equals(CapabilitySid, other.CapabilitySid, StringComparison.Ordinal)
        && string.Equals(PreGrantSddl, other.PreGrantSddl, StringComparison.Ordinal)
        && FolderLists.Same(TraverseFolders, other.TraverseFolders);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Path, CapabilitySid);
}

/// <summary><c>toolchain.revoked</c>: a toolchain grant was removed.</summary>
/// <param name="Path">The final path of the directory.</param>
public sealed record ToolchainRevoked(string Path) : EventPayload;

/// <summary>
/// <c>containment.launched</c>: a process was created inside a tier and its boundary was proven by readback.
/// Appended while the process is still suspended; it runs only after this event is durable.
/// </summary>
/// <param name="SessionId">The session the process acts for.</param>
/// <param name="Pid">The process id.</param>
/// <param name="Tier">The containment tier.</param>
/// <param name="CapabilitySids">The capability SIDs read back from the token, in ordinal order.</param>
/// <param name="JobLimits">The job limits read back from the operating system.</param>
/// <param name="ExecutablePath">The final path of the executable.</param>
/// <param name="ExecutableSha256">The digest of the executable that ran.</param>
/// <param name="Network">How Windows classed the connected networks when the process was launched (for example <c>private</c>). Present for the network tier, whose admission depended on it until plan revision 7; absent otherwise and in events written before plan revision 6.</param>
/// <param name="ExecutableVolumeSerial">The serial of the volume that holds the executable, 16 lower-case hex digits (§7.8 step 1, revision 13). Present in every launch written since plan revision 13; absent before.</param>
/// <param name="ExecutableFileId">The executable's 128-bit file id on that volume, 32 lower-case hex digits; present exactly when the serial is.</param>
/// <param name="ExecutableSize">The executable's size in bytes; present exactly when the serial is.</param>
public sealed record ContainmentLaunched(
    SessionId SessionId,
    int Pid,
    ContainmentTier Tier,
    IReadOnlyList<string> CapabilitySids,
    JobLimits JobLimits,
    string ExecutablePath,
    Sha256Digest ExecutableSha256,
    string? Network = null,
    string? ExecutableVolumeSerial = null,
    string? ExecutableFileId = null,
    long? ExecutableSize = null) : EventPayload
{
    /// <summary>Value equality, including the capability list element by element.</summary>
    public bool Equals(ContainmentLaunched? other) =>
        other is not null
        && SessionId == other.SessionId
        && Pid == other.Pid
        && Tier == other.Tier
        && CapabilitySids.SequenceEqual(other.CapabilitySids, StringComparer.Ordinal)
        && JobLimits == other.JobLimits
        && string.Equals(ExecutablePath, other.ExecutablePath, StringComparison.Ordinal)
        && ExecutableSha256 == other.ExecutableSha256
        && string.Equals(Network, other.Network, StringComparison.Ordinal)
        && string.Equals(ExecutableVolumeSerial, other.ExecutableVolumeSerial, StringComparison.Ordinal)
        && string.Equals(ExecutableFileId, other.ExecutableFileId, StringComparison.Ordinal)
        && ExecutableSize == other.ExecutableSize;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(SessionId, Pid, Tier, CapabilitySids.Count, JobLimits, ExecutablePath, ExecutableSha256);
}

/// <summary><c>containment.exited</c>: a contained process tree ended and its job was terminated.</summary>
/// <param name="Pid">The process id of the root process.</param>
/// <param name="ExitCode">The exit code of the root process; not meaningful when <paramref name="TimedOut"/> is true.</param>
/// <param name="TimedOut">Whether the job was terminated by the wall-clock limit or a cancellation.</param>
/// <param name="PeakJobMemoryBytes">The most memory the job committed at once.</param>
/// <param name="TotalProcesses">How many processes the job ever contained.</param>
public sealed record ContainmentExited(int Pid, int ExitCode, bool TimedOut, long PeakJobMemoryBytes, int TotalProcesses) : EventPayload;
