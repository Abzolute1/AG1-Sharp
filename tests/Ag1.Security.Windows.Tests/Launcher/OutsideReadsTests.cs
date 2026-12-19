using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// What a contained command can read outside its workspace (plan revision 31, rows B-P3-02 and S-P3-15): files of
/// the system and of installed programs, and any folder that every container may read and every user may write. A
/// command's output can therefore carry content from outside into the model's context, which is why every command
/// taints its session. These tests read only and change nothing.
/// </summary>
public sealed class OutsideReadsTests
{
    private static readonly SecurityIdentifier AllApplicationPackages = new("S-1-15-2-1");

    private static readonly SecurityIdentifier[] EveryUser =
    [
        new(WellKnownSidType.BuiltinUsersSid, null),
        new(WellKnownSidType.AuthenticatedUserSid, null),
        new(WellKnownSidType.WorldSid, null),
        new(WellKnownSidType.CreatorOwnerSid, null),
    ];

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task A_contained_command_reads_files_outside_the_workspace(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string hosts = Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        RunResult read = await PowerShellAsync(fixture, grant, tier, $"(Get-Content -LiteralPath '{hosts}' -TotalCount 1).Length -gt 0");
        RunResult listed = await PowerShellAsync(fixture, grant, tier, $"[IO.Directory]::GetFileSystemEntries('{programs}').Length -gt 0");

        Assert.True(read.Exit.ExitCode == 0 && string.Equals(read.Output.Trim(), "True", StringComparison.Ordinal), read.Error);
        Assert.True(listed.Exit.ExitCode == 0 && string.Equals(listed.Output.Trim(), "True", StringComparison.Ordinal), listed.Error);
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task A_contained_command_lists_every_folder_that_every_container_may_read_and_every_user_may_write(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string[] open = [.. Directory.EnumerateDirectories(data).Where(static folder => Readable(folder) && Writable(folder))];

        var unlisted = new List<string>();
        foreach (string folder in open)
        {
            RunResult run = await PowerShellAsync(fixture, grant, tier, $"[IO.Directory]::GetFileSystemEntries('{folder.Replace("'", "''", StringComparison.Ordinal)}').Length -ge 0");
            if (run.Exit.ExitCode != 0 || !string.Equals(run.Output.Trim(), "True", StringComparison.Ordinal))
            {
                unlisted.Add(folder);
            }
        }

        // Which folders a machine has is its own; each that its access lists open to every user is open to a command.
        TestContext.Current.TestOutputHelper?.WriteLine($"{open.Length} folder(s) below the program data folder are readable by every container and writable by every user.");
        Assert.Empty(unlisted);
    }

    [Fact]
    public async Task System_PowerShell_module_loads_in_a_fresh_contained_profile()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        const string script = """
            $ErrorActionPreference = 'Stop'
            try {
                Import-Module Microsoft.PowerShell.Management -ErrorAction Stop
                $null = Get-Command Get-Content -ErrorAction Stop
                'ready'
            } catch {
                [Console]::Error.WriteLine($_.Exception.Message)
                if ($_.Exception.InnerException) { [Console]::Error.WriteLine($_.Exception.InnerException.Message) }
                exit 1
            }
            """;
        RunResult result = await PowerShellAsync(fixture, grant, ContainmentTier.ReadOnly, script);
        Assert.True(result.Exit.ExitCode == 0 && string.Equals("ready", result.Output.Trim(), StringComparison.Ordinal), result.Error);
    }

    private static Task<RunResult> PowerShellAsync(ContainmentFixture fixture, WorkspaceGrant grant, ContainmentTier tier, string script) =>
        fixture.RunAsync(ContainmentFixture.Request(grant, tier, fixture.NewSession(), "powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script));

    private static bool Readable(string folder) =>
        RulesOf(folder).Any(static rule => rule.AccessControlType == AccessControlType.Allow
            && rule.IdentityReference.Equals(AllApplicationPackages)
            && rule.FileSystemRights.HasFlag(FileSystemRights.ListDirectory));

    private static bool Writable(string folder) =>
        RulesOf(folder).Any(static rule => rule.AccessControlType == AccessControlType.Allow
            && EveryUser.Contains((SecurityIdentifier)rule.IdentityReference)
            && (rule.FileSystemRights & (FileSystemRights.CreateFiles | FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.CreateDirectories)) != default);

    /// <summary>The allow and deny rules that apply to the folder itself; none when this user may not read them.</summary>
    private static FileSystemAccessRule[] RulesOf(string folder)
    {
        try
        {
            return
            [
                .. new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Access)
                    .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>()
                    .Where(static rule => !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)),
            ];
        }
        catch (Exception unreadable) when (unreadable is UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }
}
