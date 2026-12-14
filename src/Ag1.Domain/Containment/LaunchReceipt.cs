using Ag1.Domain.Primitives;

namespace Ag1.Domain.Containment;

/// <summary>Proof of how a contained process was started, gathered before its first instruction ran.</summary>
/// <param name="Pid">The process id.</param>
/// <param name="JobLimitsReadBack">The job limits as queried back from the operating system.</param>
/// <param name="TokenFacts">The token and job facts as read from the suspended process.</param>
/// <param name="ExecutableSha256">The digest of the executable file; the file was held open from hashing to process creation.</param>
/// <param name="ExecutablePath">The final path of the executable that ran.</param>
/// <param name="NetworkClasses">How the operating system classed the connected networks when the process was launched. Recorded for the network tier; null for every other tier.</param>
/// <param name="ExecutableVolumeSerial">The serial of the volume that holds the executable (design spec §7.8 step 1, revision 13). The launcher always sets it; test doubles that start no process leave it out.</param>
/// <param name="ExecutableFileId">The executable's 128-bit file id on that volume, read from the pinned handle.</param>
/// <param name="ExecutableSize">The executable's size in bytes, which is also the number of bytes hashed.</param>
public sealed record LaunchReceipt(
    int Pid,
    JobLimits JobLimitsReadBack,
    TokenFacts TokenFacts,
    Sha256Digest ExecutableSha256,
    string ExecutablePath,
    string? NetworkClasses = null,
    ulong? ExecutableVolumeSerial = null,
    UInt128? ExecutableFileId = null,
    long? ExecutableSize = null);
