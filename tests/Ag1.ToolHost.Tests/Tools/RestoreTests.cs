using System.Security.Cryptography;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The tool host's internal <c>restore</c> (design spec P4.4 contract 18; plan revision 50, U3), against real
/// files: the before-image comes back byte for byte, a file that is not text included, up to the largest write; a file
/// the change created is removed; a file that is no longer what the change left is not touched; nothing is written in
/// T1, and content that is not base64 is refused.
/// </summary>
public sealed class RestoreTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task The_before_image_comes_back_byte_for_byte_only_over_the_file_the_change_left()
    {
        byte[] image = [0xFF, 0xFE, 0x00, 0x80, 0x0A, 0xC3];
        byte[] left = "after the change\n"u8.ToArray();
        string path = Path.Combine(_bench.Files.Root, "data.bin");
        await File.WriteAllBytesAsync(path, left, TestContext.Current.CancellationToken);

        ToolRun restored = await RestoreAsync("data.bin", left, image);
        ToolRun again = await RestoreAsync("data.bin", left, image);

        Assert.Equal((ToolStatus.Succeeded, EffectCertainty.Committed), (restored.Status, restored.Receipt.Effect));
        Assert.Equal(image, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.PathCasMismatch.Value, EffectCertainty.None), (again.Status, again.ErrorCode, again.Receipt.Effect));
        Assert.Equal(image, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_file_the_change_created_is_removed_and_one_changed_since_is_kept()
    {
        _bench.Files.Write("made.txt", "created\n");
        _bench.Files.Write("edited.txt", "edited by someone\n");

        ToolRun removed = await RestoreAsync("made.txt", "created\n"u8.ToArray(), image: null);
        ToolRun kept = await RestoreAsync("edited.txt", "created\n"u8.ToArray(), image: null);

        Assert.Equal(ToolStatus.Succeeded, removed.Status);
        Assert.False(File.Exists(Path.Combine(_bench.Files.Root, "made.txt")));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.PathCasMismatch.Value), (kept.Status, kept.ErrorCode));
        Assert.True(File.Exists(Path.Combine(_bench.Files.Root, "edited.txt")));
    }

    [Fact]
    public async Task A_before_image_as_large_as_one_restore_carries_comes_back_whole()
    {
        // The arguments of one call are at most 1 MiB of JSON, and the content is base64 in them (plan revision 50, U8).
        byte[] image = RandomNumberGenerator.GetBytes(760 * 1024);
        _bench.Files.Write("big.bin", "small now");

        ToolRun restored = await RestoreAsync("big.bin", "small now"u8.ToArray(), image);

        Assert.Equal(ToolStatus.Succeeded, restored.Status);
        Assert.Equal(SHA256.HashData(image), SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(_bench.Files.Root, "big.bin"), TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Nothing_is_written_in_the_read_only_tier_or_from_content_that_is_not_base64()
    {
        _bench.Files.Write("notes.txt", "after\n");
        string expected = Hex("after\n"u8.ToArray());

        ToolRun readOnly = await _bench.RunAsync("restore", "{\"path\":\"notes.txt\",\"expectedSha256\":\"" + expected + "\",\"contentBase64\":\"YmVmb3JlCg==\"}", ContainmentTier.ReadOnly);
        ToolRun notBase64 = await _bench.RunAsync("restore", "{\"path\":\"notes.txt\",\"expectedSha256\":\"" + expected + "\",\"contentBase64\":\"not base64!\"}", ContainmentTier.Write);
        ToolRun absent = await _bench.RunAsync("restore", "{\"path\":\"notes.txt\",\"expectedSha256\":\"absent\"}", ContainmentTier.Write);

        Assert.Equal((ToolStatus.Failed, ErrorCodes.PathAccessDenied.Value), (readOnly.Status, readOnly.ErrorCode));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (notBase64.Status, notBase64.ErrorCode));
        Assert.Equal((ToolStatus.Failed, ErrorCodes.ToolArgumentsInvalid.Value), (absent.Status, absent.ErrorCode));
        Assert.Equal("after\n", await File.ReadAllTextAsync(Path.Combine(_bench.Files.Root, "notes.txt"), TestContext.Current.CancellationToken));
    }

    private Task<ToolRun> RestoreAsync(string path, byte[] after, byte[]? image) =>
        _bench.RunAsync(
            "restore",
            "{\"path\":\"" + path + "\",\"expectedSha256\":\"" + Hex(after) + "\"" + (image is null ? string.Empty : ",\"contentBase64\":\"" + Convert.ToBase64String(image) + "\"") + "}",
            ContainmentTier.Write);

    private static string Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));
}
