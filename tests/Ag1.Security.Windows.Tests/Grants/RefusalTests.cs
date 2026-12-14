using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// Design spec AC-2.07, last sentence: every refusal reason of contract 3 step 2 has a test. A refusal comes
/// before any change: the directory's descriptor is what it was and nothing is journaled.
/// </summary>
public sealed class RefusalTests
{
    private const string Profile = @"C:\Users\someone";

    private static readonly GrantEnvironment Machine = new(
        [Profile, @"E:\Profiles\someone"],
        [@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData"],
        @"C:\Users\someone\AppData\Local\AG1Sharp",
        @"C:\Users\someone\AppData\Local\Programs\AG1Sharp",
        [.. GrantEnvironment.ProfileCredentialDirectories.Select(static relative => Path.Combine(Profile, relative))],
        [@"D:\work\granted"])
    {
        ProgramFiles = [@"C:\Program Files", @"C:\Program Files (x86)"],
        ClosedToToolchains = [@"C:\Windows", @"C:\ProgramData"],
        NeverToolchains = [@"C:\Program Files\WindowsApps", @"C:\Program Files (x86)\WindowsApps"],
        CredentialFiles = [.. GrantEnvironment.ProfileCredentialFiles.Select(static relative => Path.Combine(Profile, relative))],
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, GrantRefusal> Rules => new()
    {
        { @"C:\", GrantRefusal.VolumeRoot },
        { @"D:\", GrantRefusal.VolumeRoot },
        { Profile, GrantRefusal.UserProfile },
        { @"C:\Users", GrantRefusal.UserProfile },
        { @"C:\Windows", GrantRefusal.SystemDirectory },
        { @"C:\Windows\System32\drivers", GrantRefusal.SystemDirectory },
        { @"C:\Program Files\Tool", GrantRefusal.SystemDirectory },
        { @"C:\Program Files (x86)\Tool", GrantRefusal.SystemDirectory },
        { @"C:\ProgramData\Vendor", GrantRefusal.SystemDirectory },
        { @"C:\Users\someone\AppData\Local\AG1Sharp", GrantRefusal.DataRoot },
        { @"C:\Users\someone\AppData\Local\AG1Sharp\sessions", GrantRefusal.DataRoot },
        { @"C:\Users\someone\AppData\Local", GrantRefusal.DataRoot },
        { @"C:\Users\someone\AppData\Local\Programs\AG1Sharp", GrantRefusal.Installation },
        { @"C:\Users\someone\AppData\Local\Programs\AG1Sharp\contained", GrantRefusal.Installation },
        { @"C:\Users\someone\AppData\Local\Programs", GrantRefusal.Installation },
        { @"C:\Users\someone\AppData\Local\Programs\AG1Sharp-old", GrantRefusal.None },
        { @"C:\Users\someone\.ssh", GrantRefusal.HoldsCredentials },
        { @"C:\Users\someone\.ssh\keys", GrantRefusal.HoldsCredentials },
        { @"C:\Users\someone\AppData\Roaming", GrantRefusal.HoldsCredentials },
        { @"C:\Users\someone\AppData\Local\Microsoft", GrantRefusal.HoldsCredentials },
        { @"D:\work\granted", GrantRefusal.OverlapsExistingGrant },
        { @"D:\work\granted\inner", GrantRefusal.OverlapsExistingGrant },
        { @"D:\work", GrantRefusal.OverlapsExistingGrant },
        { @"C:\Users\someone\source\repo", GrantRefusal.None },
        { @"C:\Users\someone\.sshx", GrantRefusal.None },
        { @"D:\work\granted-too", GrantRefusal.None },
        { @"C:\WindowsApps", GrantRefusal.None },
        { @"E:\Profiles\someone", GrantRefusal.UserProfile },
        { @"E:\Profiles", GrantRefusal.UserProfile },
        { @"C:\Users\someone\.config\gh", GrantRefusal.HoldsCredentials },
        { @"C:\Users\someone\.gnupg", GrantRefusal.HoldsCredentials },
        { @"C:\Users\someone\AppData\Local\Google\Chrome\User Data\Default", GrantRefusal.HoldsCredentials },
        { @"C:\Users\someone\.cargo\bin", GrantRefusal.None },
    };

    /// <summary>
    /// Audit 2026-12-02, T1 and C9: a toolchain may lie inside Program Files, which is read in place; never in its Store apps,
    /// Windows or ProgramData, never the Program Files directories themselves; and never a directory that is or holds a
    /// credential file of the profile, whether the file exists or not.
    /// </summary>
    public static TheoryData<string, GrantRefusal, bool> ToolchainRules => new()
    {
        { @"C:\Program Files\dotnet", GrantRefusal.None, true },
        { @"C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Tools\MSVC\14.44", GrantRefusal.None, true },
        { @"C:\Program Files", GrantRefusal.SystemDirectory, false },
        { @"C:\Program Files\WindowsApps\PythonSoftwareFoundation.Python.3.12", GrantRefusal.SystemDirectory, false },
        { @"C:\Program Files\WindowsApps", GrantRefusal.SystemDirectory, false },
        { @"C:\ProgramData\chocolatey\bin", GrantRefusal.SystemDirectory, false },
        { @"C:\Windows\System32", GrantRefusal.SystemDirectory, false },
        { @"C:\Users\someone\.cargo", GrantRefusal.HoldsCredentials, false },
        { @"C:\Users\someone\.cargo\bin", GrantRefusal.None, false },
        { @"C:\Users\someone\.cargo\registry", GrantRefusal.None, false },
        { @"C:\Users\someone\AppData\Roaming\NuGet", GrantRefusal.HoldsCredentials, false },
        { @"C:\Users\someone\.m2", GrantRefusal.HoldsCredentials, false },
        { @"C:\Users\someone\.m2\repository", GrantRefusal.None, false },
        { @"C:\Users\someone\.nuget\packages", GrantRefusal.None, false },
        { @"C:\Users\someone\.config", GrantRefusal.HoldsCredentials, false },
        { @"C:\Users\someone\AppData\Roaming\GitHub CLI", GrantRefusal.HoldsCredentials, false },
        { @"C:\Users\someone\AppData\Local\Programs\Python\Python314", GrantRefusal.None, false },
        { @"D:\tools\node", GrantRefusal.None, false },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void The_rules_refuse_what_the_plan_lists_and_nothing_beside_it(string path, GrantRefusal expected)
    {
        var target = new GrantTarget(path, VolumeSerial: 1, FileId: 2, "NTFS");

        Assert.Equal(expected, GrantRules.Check(target, Machine));
        Assert.Equal(expected, GrantRules.Check(target with { Path = path.ToUpperInvariant() }, Machine));
    }

    [Theory]
    [MemberData(nameof(ToolchainRules))]
    public void The_toolchain_rules_read_program_files_in_place_and_refuse_credentials_and_system_places(string path, GrantRefusal expected, bool inProgramFiles)
    {
        var target = new GrantTarget(path, VolumeSerial: 1, FileId: 2, "NTFS");

        Assert.Equal((expected, inProgramFiles), GrantRules.CheckToolchain(target, Machine));
        Assert.Equal((expected, inProgramFiles), GrantRules.CheckToolchain(target with { Path = path.ToUpperInvariant() }, Machine));
    }

    [Fact]
    public void A_protected_place_reached_through_a_junction_is_known_by_its_final_path_too()
    {
        using var workspace = new TestWorkspace();
        string real = Directory.CreateDirectory(Path.Combine(workspace.Outside, "real-profile")).FullName;
        string link = Path.Combine(workspace.Outside, "profile-link");
        TestWorkspace.CreateJunction(link, real);
        try
        {
            string[] places = GrantEnvironment.Places(link);
            var environment = Machine with { UserProfile = places };

            Assert.Equal([link, real], places, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(GrantRefusal.UserProfile, GrantRules.Check(new GrantTarget(real, 1, 2, "NTFS"), environment));
            Assert.Equal(GrantRefusal.UserProfile, GrantRules.CheckToolchain(new GrantTarget(Path.GetDirectoryName(real)!, 1, 2, "NTFS"), environment).Refusal);
            Assert.Equal(GrantRefusal.None, GrantRules.Check(new GrantTarget(Path.Combine(real, "source"), 1, 2, "NTFS"), environment));
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public void Only_ntfs_volumes_and_trees_of_at_most_half_a_million_entries_are_granted()
    {
        var target = new GrantTarget(@"E:\repo", VolumeSerial: 1, FileId: 2, "NTFS");

        Assert.Equal(GrantRefusal.None, GrantRules.Check(target, Machine));
        Assert.Equal(GrantRefusal.NotNtfs, GrantRules.Check(target with { FileSystem = "FAT32" }, Machine));
        Assert.Equal(GrantRefusal.NotNtfs, GrantRules.Check(target with { FileSystem = "ReFS" }, Machine));
        Assert.Equal(GrantRefusal.None, GrantRules.CheckSize(0));
        Assert.Equal(GrantRefusal.None, GrantRules.CheckSize(GrantTarget.MaxEntries));
        Assert.Equal(GrantRefusal.TooLarge, GrantRules.CheckSize(GrantTarget.MaxEntries + 1L));
        Assert.Equal(500_000, GrantTarget.MaxEntries);
    }

    [Fact]
    public async Task The_machines_own_protected_directories_are_refused_untouched()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        (string Directory, GrantRefusal Reason)[] refused =
        [
            (Path.GetPathRoot(Environment.SystemDirectory)!, GrantRefusal.VolumeRoot),
            (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), GrantRefusal.UserProfile),
            (Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))!, GrantRefusal.UserProfile),
            (Environment.GetFolderPath(Environment.SpecialFolder.Windows), GrantRefusal.SystemDirectory),
            (Environment.SystemDirectory, GrantRefusal.SystemDirectory),
            (Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), GrantRefusal.SystemDirectory),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), GrantRefusal.SystemDirectory),
            (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft"), GrantRefusal.HoldsCredentials),
            (@"\\localhost\c$\Windows", GrantRefusal.UncOrDevicePath),
            (@"\\?\C:\Windows", GrantRefusal.UncOrDevicePath),
            (@"\\.\C:\", GrantRefusal.UncOrDevicePath),
            (string.Empty, GrantRefusal.UncOrDevicePath),
            ("relative-directory", GrantRefusal.NotADirectory),
            (Path.Combine(fixture.NewDirectory("gone"), "never-created"), GrantRefusal.NotADirectory),
            (Path.Combine(Environment.SystemDirectory, "cmd.exe"), GrantRefusal.NotADirectory),
        ];

        foreach ((string directory, GrantRefusal reason) in refused)
        {
            GrantRefusedException workspace = await Assert.ThrowsAsync<GrantRefusedException>(async () => await fixture.Store.GrantAsync(directory, Ct));
            GrantRefusedException toolchain = await Assert.ThrowsAsync<GrantRefusedException>(async () => await fixture.Store.GrantToolchainAsync(new Domain.Ids.WorkspaceId(1), directory, Ct));
            Assert.True(reason == workspace.Reason, $"'{directory}' as a workspace: expected {reason}, got {workspace.Reason}");
            Assert.True(reason == toolchain.Reason, $"'{directory}' as a toolchain: expected {reason}, got {toolchain.Reason}");
            Assert.Equal(ErrorCodes.GrantRefused, workspace.Code);
            Assert.Equal(ErrorClass.Policy, workspace.Class);
        }

        await RequireNothingJournaledAsync(fixture);
    }

    [Fact]
    public async Task A_link_or_anything_reached_through_one_is_refused()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string real = fixture.NewDirectory("real");
        string inner = Directory.CreateDirectory(Path.Combine(real, "inner")).FullName;
        string link = Path.Combine(fixture.NewDirectory("links"), "link");
        TestWorkspace.CreateJunction(link, real);
        string before = DirectoryAcl.ReadSddl(inner);
        try
        {
            GrantRefusedException direct = await Assert.ThrowsAsync<GrantRefusedException>(async () => await fixture.Store.GrantAsync(link, Ct));
            GrantRefusedException through = await Assert.ThrowsAsync<GrantRefusedException>(async () => await fixture.Store.GrantAsync(Path.Combine(link, "inner"), Ct));

            Assert.Equal(GrantRefusal.ReparsePoint, direct.Reason);
            Assert.Equal(GrantRefusal.ReparsePoint, through.Reason);
            Assert.Equal(before, DirectoryAcl.ReadSddl(inner), StringComparer.Ordinal);
            await RequireNothingJournaledAsync(fixture);
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public async Task A_directory_inside_or_around_an_existing_grant_or_the_data_root_is_refused()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string outer = fixture.NewDirectory("outer");
        string granted = Directory.CreateDirectory(Path.Combine(outer, "granted")).FullName;
        string inner = Directory.CreateDirectory(Path.Combine(granted, "inner")).FullName;
        string tools = fixture.NewDirectory("tools");
        Directory.CreateDirectory(Path.Combine(fixture.Options.DataRoot, "sessions"));
        string contained = Directory.CreateDirectory(Path.Combine(fixture.Options.Installation, "contained")).FullName;
        WorkspaceGrant grant = await fixture.Store.GrantAsync(granted, Ct);
        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, tools, Ct);
        (string Directory, GrantRefusal Reason)[] refused =
        [
            (granted, GrantRefusal.OverlapsExistingGrant),
            (inner, GrantRefusal.OverlapsExistingGrant),
            (outer, GrantRefusal.OverlapsExistingGrant),
            (tools, GrantRefusal.OverlapsExistingGrant),
            (fixture.Options.DataRoot, GrantRefusal.DataRoot),
            (Path.Combine(fixture.Options.DataRoot, "sessions"), GrantRefusal.DataRoot),
            (Path.GetDirectoryName(fixture.Options.DataRoot)!, GrantRefusal.DataRoot),
            (fixture.Options.Installation, GrantRefusal.Installation),
            (contained, GrantRefusal.Installation),
        ];

        foreach ((string directory, GrantRefusal reason) in refused)
        {
            GrantRefusedException error = await Assert.ThrowsAsync<GrantRefusedException>(async () => await fixture.Store.GrantAsync(directory, Ct));
            Assert.True(reason == error.Reason, $"'{directory}': expected {reason}, got {error.Reason}");
        }

        Assert.Equal([grant], await fixture.Store.ListAsync(Ct));
        Assert.Single(await fixture.Store.ListToolchainsAsync(Ct));
    }

    [Fact]
    public void Entries_are_counted_without_entering_links()
    {
        using var workspace = new TestWorkspace();
        workspace.Write(Path.Combine("a", "one.txt"), "1");
        workspace.Write(Path.Combine("a", "b", "two.txt"), "2");
        File.WriteAllText(Path.Combine(workspace.Outside, "outside-1.txt"), "x");
        File.WriteAllText(Path.Combine(workspace.Outside, "outside-2.txt"), "x");
        workspace.Junction("link", workspace.Outside);

        GrantTarget target = GrantTarget.Resolve(workspace.Root + @"\");

        // a, a\one.txt, a\b, a\b\two.txt and the link itself; nothing behind the link.
        Assert.Equal(5, target.CountEntries());
        Assert.Equal(workspace.Root, target.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("NTFS", target.FileSystem);
        Assert.Equal(workspace.Grant.VolumeSerial, target.VolumeSerial);
        Assert.Equal(workspace.Grant.FileId, target.FileId);
    }

    private static async Task RequireNothingJournaledAsync(ContainmentFixture fixture)
    {
        Assert.Empty(await fixture.Store.ListAsync(Ct));
        Assert.Empty(await fixture.Store.ListToolchainsAsync(Ct));
        await using Journal.JournalReader reader = fixture.Journal.OpenReader();
        Journal.JournalStatistics statistics = await reader.GetStatisticsAsync(Ct);
        Assert.Equal(0, statistics.WorkspaceGrants);
        Assert.Equal(0, statistics.ToolchainGrants);
    }
}
