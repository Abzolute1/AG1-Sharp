using System.Buffers.Binary;
using System.Security.Cryptography;
using Ag1.Domain.Ids;

namespace Ag1.Domain.Containment;

/// <summary>
/// The installed Host's container names (2026-12-03): the stem is derived from the granted folder's identity (its volume serial and
/// 128-bit file id) and the installation's data root, and from nothing else. Opening a folder that is granted already starts nothing
/// new, and every session of a workspace runs in the workspace's containers (only the scratch capability is per session); with this,
/// granting the same folder again after a revoke, a lost journal or a reinstall into the same data root runs in the containers it had
/// before, so it consumes no new entry of Windows' table of AppContainers. A user consumes at most four entries per distinct folder,
/// and only as its tiers are used: the grant's own check starts the read-only and write tiers, the network tier and the verifiers
/// start when first needed.
/// <para>
/// Why this keeps two workspaces apart. What a contained process may reach in a workspace comes from the capabilities in its token
/// (<see cref="CapabilityNames.WorkspaceRead"/>, <see cref="CapabilityNames.WorkspaceWrite"/>), which stay per grant: a container's
/// own SID is on no access list of any workspace. What a container's SID does give is access to the processes and named objects of
/// the same container, and to its profile folder. Two different folders have different identities, so different containers (the key
/// is 128 bits of SHA-256; the grant store also refuses a grant whose stem a grant in force already has, which only a collision of
/// SHA-256 could cause). Two installations, a test's Host and the user's, never share a container either: the data root is part of
/// the key. The same folder can never be granted twice at once in one installation (a grant may not overlap one in force); revoking
/// ends every tool host of the workspace before anything else, every contained process is in a job that ends with its tool host or
/// with the Host, and the revoke deletes the profiles, so a later grant of the folder starts with a fresh profile and nothing of the
/// earlier grant running. What could pass between the two grants is what the earlier grant could already leave in the folder itself.
/// The tests' pool reuses stems between different folders over time under the same rule: one holder at a time, and the profiles
/// deleted before the stem is held again.
/// </para>
/// <para>
/// Why the verifiers keep a container of their own per workspace. The verifiers run in the write tier with the workspace's write
/// capability; a verifiers' container shared by two workspaces would let a verifier of one open a process of the other's verifiers
/// and use its token, which holds that workspace's capabilities. One per workspace it stays, and so does each tier's.
/// </para>
/// </summary>
public sealed class FolderContainers : IContainerNames
{
    private static readonly byte[] Label = "ag1s.container.v2"u8.ToArray();

    private readonly byte[] _installation;

    /// <summary>The names of the installation whose data is in <paramref name="dataRoot"/>, a full path.</summary>
    public FolderContainers(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _installation = Installation(dataRoot);
    }

    /// <inheritdoc />
    public ValueTask<string> StemOfAsync(WorkspaceId workspaceId, ulong volumeSerial, UInt128 fileId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(StemOf(volumeSerial, fileId));

    /// <summary>The stem of the folder with this identity.</summary>
    public string StemOf(ulong volumeSerial, UInt128 fileId) => CapabilityNames.ContainerStem(KeyOf(_installation, volumeSerial, fileId));

    /// <summary>
    /// The key of a folder: the first 128 bits of SHA-256 over a fixed label, the installation (its data root in upper case, with
    /// its length), the volume serial and the file id.
    /// </summary>
    public static UInt128 KeyOf(ReadOnlySpan<byte> installation, ulong volumeSerial, UInt128 fileId)
    {
        byte[] input = new byte[Label.Length + sizeof(int) + installation.Length + sizeof(ulong) + 16];
        Span<byte> rest = input;
        Label.CopyTo(rest);
        rest = rest[Label.Length..];
        BinaryPrimitives.WriteInt32BigEndian(rest, installation.Length);
        installation.CopyTo(rest[sizeof(int)..]);
        rest = rest[(sizeof(int) + installation.Length)..];
        BinaryPrimitives.WriteUInt64BigEndian(rest, volumeSerial);
        BinaryPrimitives.WriteUInt128BigEndian(rest[sizeof(ulong)..], fileId);
        return BinaryPrimitives.ReadUInt128BigEndian(SHA256.HashData(input));
    }

    /// <summary>An installation as the key reads it: its data root, without a trailing separator, in upper case, as UTF-8.</summary>
    public static byte[] Installation(string dataRoot)
    {
        ArgumentNullException.ThrowIfNull(dataRoot);
        return System.Text.Encoding.UTF8.GetBytes(dataRoot.TrimEnd('\\', '/').ToUpperInvariant());
    }
}
