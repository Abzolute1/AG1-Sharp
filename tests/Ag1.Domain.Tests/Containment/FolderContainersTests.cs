using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;

namespace Ag1.Domain.Tests.Containment;

/// <summary>
/// The installed Host's container names (2026-12-03): named by the granted folder's identity and the installation's data root, so
/// granting the same folder again, under any workspace id, after a revoke, a lost journal or a reinstall into the same data root,
/// runs in the containers it had and takes no new entry of Windows' table; two folders, or two installations, never share them.
/// </summary>
public sealed class FolderContainersTests
{
    private const string Installed = @"C:\Users\someone\AppData\Local\AG1Sharp";

    private static readonly FolderContainers Names = new(Installed);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_same_folder_has_the_same_containers_whatever_its_workspace_id()
    {
        string first = await Names.StemOfAsync(new WorkspaceId(1), 0xCAFE, 0xBEEF, Ct);
        string again = await Names.StemOfAsync(new WorkspaceId(2), 0xCAFE, 0xBEEF, Ct);
        string reinstalled = await new FolderContainers(Installed.ToLowerInvariant() + @"\").StemOfAsync(new WorkspaceId(3), 0xCAFE, 0xBEEF, Ct);

        Assert.Equal(first, again, StringComparer.Ordinal);
        Assert.Equal(first, reinstalled, StringComparer.Ordinal);
        Assert.True(CapabilityNames.IsContainerStem(first), first);
    }

    [Fact]
    public void Another_volume_another_file_id_or_another_installation_is_another_container()
    {
        string folder = Names.StemOf(0xCAFE, 0xBEEF);

        Assert.NotEqual(folder, Names.StemOf(0xCAFF, 0xBEEF), StringComparer.Ordinal);
        Assert.NotEqual(folder, Names.StemOf(0xCAFE, 0xBEF0), StringComparer.Ordinal);
        Assert.NotEqual(folder, new FolderContainers(@"C:\other\data").StemOf(0xCAFE, 0xBEEF), StringComparer.Ordinal);
        Assert.NotEqual(Names.StemOf(0, 1), Names.StemOf(1, 0), StringComparer.Ordinal);
        Assert.NotEqual(Names.StemOf(0, (UInt128)1 << 64), Names.StemOf(0, 1), StringComparer.Ordinal);
    }

    [Fact]
    public void A_folders_name_never_changes_between_builds()
    {
        // The key: the first 128 bits of SHA-256 over "ag1s.container.v2", the data root's length (4 bytes) and its upper-case UTF-8,
        // the serial (8 bytes) and the file id (16 bytes), big-endian. A change here would move every user's workspaces to new
        // containers: one more entry each in Windows' table.
        byte[] root = Encoding.UTF8.GetBytes(Installed.ToUpperInvariant());
        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, root.Length);
        byte[] input = [.. "ag1s.container.v2"u8, .. length, .. root, 0x01, 0x23, 0x45, 0x67, 0x89, 0xab, 0xcd, 0xef, .. new byte[15], 0x42];

        Assert.Equal("ag1s.ct." + Convert.ToHexStringLower(SHA256.HashData(input))[..32], Names.StemOf(0x0123_4567_89ab_cdef, 0x42), StringComparer.Ordinal);
    }
}
