using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Grants;

/// <summary>
/// Audit 2026-12-02, T1, T2, C4 and C9: what a granted toolchain directory is, read from its layout; what it puts on the
/// contained search path; whether every container can already read it; and the credentials a toolchain tree may not hold.
/// </summary>
public sealed class ToolchainLayoutTests : IDisposable
{
    private readonly TestWorkspace _files = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _files.Dispose();

    [Fact]
    public void A_directory_is_programs_unless_it_has_a_package_caches_layout()
    {
        Assert.Equal(ToolchainRole.Programs, ToolchainLayout.RoleOf(Make("tools", "bin/tool.exe")));
        Assert.Equal(ToolchainRole.NuGetPackages, ToolchainLayout.RoleOf(Make("nuget", "newtonsoft.json/13.0.3/.nupkg.metadata")));
        Assert.Equal(ToolchainRole.NpmCache, ToolchainLayout.RoleOf(Make("npm", "_cacache/index-v5/x")));
        Assert.Equal(ToolchainRole.CargoRegistry, ToolchainLayout.RoleOf(Make("registry", "index/x", "cache/x")));
        Assert.Equal(ToolchainRole.PipCache, ToolchainLayout.RoleOf(Make("pip", "http-v2/x")));
        Assert.Equal(ToolchainRole.GoModules, ToolchainLayout.RoleOf(Make("mod", "cache/download/x")));
        Assert.Equal(ToolchainRole.RustupHome, ToolchainLayout.RoleOf(Make("rustup", "toolchains/stable/x", "settings.toml")));
    }

    [Fact]
    public void Programs_put_their_root_then_bin_cmd_and_scripts_on_the_search_path_and_a_cache_puts_nothing()
    {
        string tools = Make("git", "git-bash.exe", "bin/git.exe", "cmd/git.exe", "usr/bin/ls.exe");
        string python = Make("python", "python.exe", "Scripts/pip.exe");
        string nuget = Make("nuget", "a/1.0.0/.nupkg.metadata");

        Assert.Equal([tools, Path.Combine(tools, "bin"), Path.Combine(tools, "cmd")], ToolchainLayout.SearchDirectories(tools, ToolchainRole.Programs));
        Assert.Equal([python, Path.Combine(python, "Scripts")], ToolchainLayout.SearchDirectories(python, ToolchainRole.Programs));
        Assert.Empty(ToolchainLayout.SearchDirectories(nuget, ToolchainLayout.RoleOf(nuget)));
    }

    [Fact]
    public void Containers_may_read_a_directory_only_through_an_inherited_read_and_execute_entry_for_all_of_them_or_the_toolchain_capability()
    {
        string sid = CapabilitySids.Derive(CapabilityNames.Toolchain);
        string plain = Make("plain", "a.txt");
        string self = Make("self-only", "a.txt");
        string both = Make("both", "a.txt");
        string denied = Make("denied", "a.txt");
        Allow(self, DirectoryAcl.AllApplicationPackages, InheritanceFlags.None, AccessControlType.Allow);
        Allow(both, sid, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, AccessControlType.Allow);
        Allow(denied, DirectoryAcl.AllApplicationPackages, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, AccessControlType.Allow);
        Allow(denied, DirectoryAcl.AllApplicationPackages, InheritanceFlags.None, AccessControlType.Deny);

        Assert.False(DirectoryAcl.ContainersMayRead(plain, sid));
        Assert.False(DirectoryAcl.ContainersMayRead(self, sid));
        Assert.True(DirectoryAcl.ContainersMayRead(both, sid));
        Assert.False(DirectoryAcl.ContainersMayRead(denied, sid));

        // Program Files states its entry for all app containers in generic rights; the SDK inherits it.
        string sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        Assert.True(DirectoryAcl.ContainersMayRead(sdk, sid));
    }

    [Fact]
    public void A_tree_holding_a_credential_is_found_by_name_and_a_package_managers_configuration_by_its_token()
    {
        string clean = Make("clean", "bin/tool.exe", "node_modules/npm/.npmrc");
        string key = Make("key", "deep/down/id_ed25519");
        string npm = Make("npm", "etc/x");
        File.WriteAllText(Path.Combine(npm, "etc", ".npmrc"), "//registry.npmjs.org/:_authToken=npm_SECRET\n");
        string nuget = Make("nuget", "x");
        File.WriteAllText(Path.Combine(nuget, "NuGet.Config"), "<configuration><packageSourceCredentials><feed><add key=\"ClearTextPassword\" value=\"s\" /></feed></packageSourceCredentials></configuration>");

        Assert.Null(GrantTarget.Resolve(clean).Survey(lookForCredentials: true).CredentialFile);
        Assert.Equal(Path.Combine(key, "deep", "down", "id_ed25519"), GrantTarget.Resolve(key).Survey(lookForCredentials: true).CredentialFile, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(Path.Combine(npm, "etc", ".npmrc"), GrantTarget.Resolve(npm).Survey(lookForCredentials: true).CredentialFile, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(Path.Combine(nuget, "NuGet.Config"), GrantTarget.Resolve(nuget).Survey(lookForCredentials: true).CredentialFile, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(5, GrantTarget.Resolve(clean).Survey(lookForCredentials: false).Count);
    }

    [Fact]
    public async Task A_toolchain_tree_that_holds_a_credential_is_refused_naming_the_file_and_left_untouched()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string tools = fixture.NewDirectory("tools");
        Directory.CreateDirectory(Path.Combine(tools, "conf"));
        await File.WriteAllTextAsync(Path.Combine(tools, "conf", ".npmrc"), "_auth=c2VjcmV0\n", Ct);
        string before = DirectoryAcl.ReadSddl(tools);

        GrantRefusedException refused = await Assert.ThrowsAsync<GrantRefusedException>(async () => await fixture.Store.PrepareToolchainGrantAsync(tools, Ct));
        GrantRefusedException direct = await Assert.ThrowsAsync<GrantRefusedException>(async () => await fixture.Store.GrantToolchainAsync(new Domain.Ids.WorkspaceId(5), tools, Ct));

        Assert.Equal((GrantRefusal.HoldsCredentials, GrantRefusal.HoldsCredentials), (refused.Reason, direct.Reason));
        Assert.Contains(Path.Combine(tools, "conf", ".npmrc"), refused.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, DirectoryAcl.ReadSddl(tools), StringComparer.Ordinal);
        Assert.Empty(await fixture.Store.ListToolchainsAsync(Ct));
    }

    [Fact]
    public async Task A_program_files_directory_no_container_can_read_is_refused_with_what_an_administrator_can_run()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string? closed = Directory.GetDirectories(programFiles)
            .FirstOrDefault(IsClosed);
        if (closed is null)
        {
            // Every install here lets app containers read it; the rule is shown on a directory of the test's own instead.
            string own = Make("closed", "a.txt");
            Assert.False(DirectoryAcl.ContainersMayRead(own, CapabilitySids.Derive(CapabilityNames.Toolchain)));
            return;
        }

        string before = DirectoryAcl.ReadSddl(closed);
        GrantRefusedException refused = await Assert.ThrowsAsync<GrantRefusedException>(async () => await fixture.Store.PrepareToolchainGrantAsync(closed, Ct));

        Assert.Equal(GrantRefusal.SystemDirectory, refused.Reason);
        Assert.Contains("icacls \"" + closed + "\" /grant \"*" + CapabilitySids.Derive(CapabilityNames.Toolchain) + ":(OI)(CI)(RX)\"", refused.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, DirectoryAcl.ReadSddl(closed), StringComparer.Ordinal);
    }

    /// <summary>A directory of Program Files whose access list can be read, that is no link, and that no container can read.</summary>
    private static bool IsClosed(string directory)
    {
        try
        {
            return !directory.EndsWith(@"\WindowsApps", StringComparison.OrdinalIgnoreCase)
                && !File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)
                && !DirectoryAcl.ContainersMayRead(directory, CapabilitySids.Derive(CapabilityNames.Toolchain));
        }
        catch (Exception unreadable) when (unreadable is ContainmentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Allow(string directory, string sid, InheritanceFlags inheritance, AccessControlType type)
    {
        var info = new DirectoryInfo(directory);
        DirectorySecurity security = info.GetAccessControl(AccessControlSections.Access);
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid), FileSystemRights.ReadAndExecute, inheritance, PropagationFlags.None, type));
        info.SetAccessControl(security);
    }

    private string Make(string name, params string[] files)
    {
        string root = Directory.CreateDirectory(Path.Combine(_files.Outside, name)).FullName;
        foreach (string file in files)
        {
            string path = Path.Combine(root, file.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
        }

        return root;
    }
}
