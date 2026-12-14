using Ag1.Domain.Containment;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// The tool host's internal <c>identity</c> (plan revision 47, design notes R10): a file's
/// volume serial, file id, size, last write and change time, the same while the file is untouched and another once it
/// is written; none for a directory or a name with no file; a hostile path refused as every tool refuses it.
/// </summary>
public sealed class IdentityTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    [Fact]
    public async Task A_file_keeps_its_identity_until_it_is_written_and_a_directory_or_nothing_has_none()
    {
        _bench.Files.Write("notes.txt", "hello");
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, "src"));

        string? first = (await IdentityAsync("notes.txt")).Identity;
        string? again = (await IdentityAsync("notes.txt")).Identity;
        await Task.Yield();
        File.SetLastWriteTimeUtc(Path.Combine(_bench.Files.Root, "notes.txt"), new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        _bench.Files.Write("notes.txt", "hello, again");
        string? written = (await IdentityAsync("notes.txt")).Identity;

        Assert.NotNull(first);
        Assert.Equal(first, again, StringComparer.Ordinal);
        Assert.NotEqual(first, written, StringComparer.Ordinal);
        string[] parts = first!.Split(':');
        Assert.Equal(5, parts.Length);
        Assert.Equal((16, 32, "5"), (parts[0].Length, parts[1].Length, parts[2]));
        Assert.Equal("12", written!.Split(':')[2]);
        Assert.Null((await IdentityAsync("src")).Identity);
        Assert.Null((await IdentityAsync("missing.txt")).Identity);
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("C:/Windows/win.ini")]
    public async Task A_path_outside_the_workspace_is_refused(string path)
    {
        ToolRun run = await _bench.RunAsync("identity", "{\"path\":\"" + path + "\"}", ContainmentTier.ReadOnly);

        Assert.Equal(ToolStatus.Failed, run.Status);
        Assert.StartsWith("AG1-PTH-", run.ErrorCode, StringComparison.Ordinal);
    }

    private async Task<IdentityData> IdentityAsync(string path)
    {
        ToolRun run = await _bench.RunAsync("identity", "{\"path\":\"" + path + "\"}", ContainmentTier.ReadOnly);
        Assert.True(run.Status == ToolStatus.Succeeded, $"{path}: {run.ErrorCode}");
        Assert.Equal(EffectCertainty.None, run.Receipt.Effect);
        return run.Data<IdentityData>();
    }
}
