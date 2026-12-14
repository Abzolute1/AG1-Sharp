using System.Diagnostics;
using System.Security.AccessControl;
using Ag1.Domain.Containment;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// Audit 2026-12-02, C3: a file in the workspace whose other name is outside it (pnpm's store, <c>git clone --local</c>) can be
/// read and cannot be changed from the write tier, while an ordinary file of the workspace stays writable; the revoke gives the
/// file its descriptor back byte for byte.
/// </summary>
public sealed class HardLinkTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string PowerShell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_hard_link_to_a_file_outside_is_read_and_cannot_be_changed_from_the_write_tier_and_an_ordinary_file_can()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string outside = Path.Combine(fixture.NewDirectory("store"), "package.js");
        await File.WriteAllTextAsync(outside, "original", Ct);
        string root = fixture.NewDirectory("workspace");
        string linked = Path.Combine(root, "linked.js");
        string own = Path.Combine(root, "own.js");
        Link(linked, outside);
        await File.WriteAllTextAsync(own, "own", Ct);
        string before = Sddl(outside);

        WorkspaceGrant grant = await fixture.Store.GrantAsync(root, Ct);
        string during = Sddl(outside);

        // PowerShell opens the files by their full paths, as a program in the workspace would; cmd cannot name a path from the
        // volume root in a container.
        string script = $"'READ ' + [IO.File]::ReadAllText('{linked}'); foreach ($f in '{linked}','{own}') {{ try {{ [IO.File]::WriteAllText($f, 'changed'); 'WRITTEN ' + [IO.Path]::GetFileName($f) }} catch {{ 'REFUSED ' + [IO.Path]::GetFileName($f) }} }}";
        RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), PowerShell, "-NoProfile", "-NonInteractive", "-Command", script));

        Assert.DoesNotContain(grant.WriteSid, during, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(grant.ReadSid, during, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("D:P", during[during.IndexOf("D:", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Equal("original", await File.ReadAllTextAsync(outside, Ct));
        Assert.Contains("READ original", run.Output, StringComparison.Ordinal);
        Assert.Contains("REFUSED linked.js", run.Output, StringComparison.Ordinal);
        Assert.Contains("WRITTEN own.js", run.Output, StringComparison.Ordinal);
        Assert.StartsWith("changed", await File.ReadAllTextAsync(own, Ct), StringComparison.Ordinal);
        Assert.True(File.Exists(HardLinks.RecordPath(fixture.Options.DataRoot, grant.WorkspaceId)));

        await fixture.Store.RevokeAsync(grant.WorkspaceId, Ct);

        Assert.Equal(before, Sddl(outside), StringComparer.Ordinal);
        Assert.False(File.Exists(HardLinks.RecordPath(fixture.Options.DataRoot, grant.WorkspaceId)));
    }

    [Fact]
    public async Task The_walk_finds_every_name_of_a_hard_linked_file_and_no_ordinary_file()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string root = fixture.NewDirectory("workspace");
        string target = Path.Combine(root, "one.js");
        await File.WriteAllTextAsync(target, "x", Ct);

        Assert.Empty(HardLinks.Find(root, Ct));
        Link(Path.Combine(root, "two.js"), target);
        Assert.Equal(2, HardLinks.Find(root, Ct).Count);
    }

    private static string Sddl(string file) => new FileInfo(file).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access);

    private static void Link(string link, string target)
    {
        var start = new ProcessStartInfo(Cmd, ["/d", "/c", "mklink", "/H", link, target]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /H failed: {process.StandardError.ReadToEnd()}");
    }
}
