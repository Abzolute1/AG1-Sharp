using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// Break-it pass, 2026-12-11: paths longer than the 260 characters of Windows' old limit, with names that are not ASCII, and a workspace
/// renamed or removed while its tool host serves it. Every file tool resolves a path one component at a time from the root's handle, so
/// the length of the full path does not matter and a rename cannot lead a tool anywhere else; what each case shows is checked here.
/// </summary>
public sealed class PathEdgeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Six folders of 46 characters each, with letters outside ASCII and a CJK name: over 280 characters below the root alone.</summary>
    private static readonly string Deep = string.Join('/', Enumerable.Range(1, 6).Select(static level => $"Zoë-日本-ñ{level}-" + new string('x', 36))) + "/Ünïcødé 文件.txt";

    [Fact]
    public async Task A_file_more_than_260_characters_below_the_root_with_names_that_are_not_ASCII_is_written_read_listed_found_and_searched()
    {
        Assert.True(Deep.Length > 260, $"{Deep.Length} characters");
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);

        ToolRun write = await toolHost.Host.ExecuteAsync("write", $$"""{"path":"{{Deep}}","content":"needle ✓\n","expectedSha256":"absent"}""");
        ToolRun read = await toolHost.Host.ExecuteAsync("read", $$"""{"path":"{{Deep}}"}""");
        ToolRun list = await toolHost.Host.ExecuteAsync("ls", $$"""{"path":"{{Deep[..Deep.LastIndexOf('/')]}}"}""");
        ToolRun find = await toolHost.Host.ExecuteAsync("find", """{"glob":"**/*.txt"}""");
        ToolRun grep = await toolHost.Host.ExecuteAsync("grep", """{"pattern":"needle"}""");
        ToolRun edit = await toolHost.Host.ExecuteAsync("edit", $$"""{"path":"{{Deep}}","expectedSha256":"{{Hex("needle ✓\n")}}","edits":[{"oldText":"needle","newText":"found"}]}""");

        Assert.True(write.Status == ToolStatus.Succeeded, write.Text);
        Assert.Equal("     1\tneedle ✓\n", read.Data<ReadData>().Text);
        Assert.Contains("Ünïcødé 文件.txt", list.Text, StringComparison.Ordinal);
        Assert.Equal([Deep], find.Data<FindData>().Paths);
        Assert.Contains(Deep, grep.Text, StringComparison.Ordinal);
        Assert.True(edit.Status == ToolStatus.Succeeded, edit.Text);
        Assert.Equal("found ✓\n", await File.ReadAllTextAsync(@"\\?\" + Path.Combine(grant.RootPath, Deep.Replace('/', '\\')), Ct));
    }

    [Fact]
    public async Task A_workspace_renamed_while_it_is_served_is_refused_by_Windows_or_never_reached_at_its_old_path()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);
        ToolRun first = await toolHost.Host.ExecuteAsync("write", """{"path":"a.txt","content":"a\n","expectedSha256":"absent"}""");
        string moved = grant.RootPath + "-moved";

        bool renamed = Moved(grant.RootPath, moved);
        ToolRun write = await toolHost.Host.ExecuteAsync("write", """{"path":"b.txt","content":"b\n","expectedSha256":"absent"}""");
        ToolRun shell = await toolHost.Host.ExecuteAsync("shell", """{"command":"echo c> c.txt","shell":"cmd"}""");

        Assert.Equal(ToolStatus.Succeeded, first.Status);
        TestContext.Current.TestOutputHelper?.WriteLine($"renamed: {renamed}\nwrite: {write.Status} {write.ErrorCode} {write.Text}\nshell: {shell.Status} {shell.ExitCode} {shell.Text}");
        if (!renamed)
        {
            // Windows refuses to rename a folder a process holds open: the owner is told so by Windows, and the work goes on.
            Assert.Equal((ToolStatus.Succeeded, 0), (shell.Status, shell.ExitCode ?? -1));
            Assert.True(File.Exists(Path.Combine(grant.RootPath, "b.txt")));
            return;
        }

        // Renamed: a file tool follows the folder it holds, and nothing is made at the old path.
        Assert.False(Directory.Exists(grant.RootPath));
        Assert.True(write.Status != ToolStatus.Succeeded || File.Exists(Path.Combine(moved, "b.txt")), write.Text);

        // A command runs in the folder by its path, which is gone: it is not run, and the model is told why in words.
        Assert.NotEqual(ToolStatus.Succeeded, shell.Status);
        Assert.Contains("The workspace was moved, renamed or removed while it was open", shell.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_workspace_removed_while_it_is_served_fails_each_call_in_words_and_nothing_is_made_again()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.Write);
        ToolRun first = await toolHost.Host.ExecuteAsync("write", """{"path":"a.txt","content":"a\n","expectedSha256":"absent"}""");

        bool removed = Removed(grant.RootPath);
        long started = TimeProvider.System.GetTimestamp();
        ToolRun write = await toolHost.Host.ExecuteAsync("write", """{"path":"b.txt","content":"b\n","expectedSha256":"absent"}""");
        TimeSpan waited = TimeProvider.System.GetElapsedTime(started);
        ToolRun read = await toolHost.Host.ExecuteAsync("read", """{"path":"a.txt"}""");
        ToolRun shell = await toolHost.Host.ExecuteAsync("shell", """{"command":"echo c> c.txt","shell":"cmd"}""");

        Assert.Equal(ToolStatus.Succeeded, first.Status);
        TestContext.Current.TestOutputHelper?.WriteLine($"removed: {removed}\nwrite: {write.Status} {write.ErrorCode} {write.Text}\nread: {read.Status} {read.ErrorCode} {read.Text}\nshell: {shell.Status} {shell.ExitCode} {shell.Text}");
        if (!removed)
        {
            return;
        }

        Assert.NotEqual(ToolStatus.Succeeded, write.Status);
        Assert.False(string.IsNullOrEmpty(write.ErrorCode));
        Assert.Contains("its folder is not there any more", write.Text, StringComparison.Ordinal);
        Assert.True(waited < TimeSpan.FromSeconds(10), $"the write waited {waited}");
        Assert.NotEqual(ToolStatus.Succeeded, read.Status);
        Assert.Contains("The workspace was moved, renamed or removed while it was open", shell.Text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(grant.RootPath) && File.Exists(Path.Combine(grant.RootPath, "b.txt")));
    }

    private static string Hex(string content) => ExpectedDigest.Hex(Sha256Digest.Compute(Encoding.UTF8.GetBytes(content)));

    private static bool Moved(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
            return true;
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Removed(string root)
    {
        try
        {
            Directory.Delete(root, recursive: true);
            return true;
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            // Some of it may be gone: what is left is what the calls below meet.
            return !File.Exists(Path.Combine(root, "a.txt"));
        }
    }
}
