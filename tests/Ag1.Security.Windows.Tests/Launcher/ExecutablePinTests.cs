using System.Diagnostics;
using System.Security.Cryptography;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Tests.Support;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec AC-2.14: the executable that was hashed is the executable that runs. While it is pinned nobody
/// can overwrite, rename or delete it; a program that exists only in the workspace or the working directory is
/// not found; and the receipt names the digest of the file that ran.
/// </summary>
public sealed class ExecutablePinTests
{
    private const int SharingViolation = unchecked((int)0x80070020);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task While_the_executable_is_pinned_no_other_process_can_overwrite_rename_or_delete_it()
    {
        var native = new InterceptingNative();
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string tool = await InstallToolAsync(fixture, grant, "pinned-tool.exe");
        byte[] before = await File.ReadAllBytesAsync(tool, Ct);
        var attempts = new List<(string What, int ExitCode)>();
        IOException? ownAttempt = null;
        native.BeforeCreate = _ =>
        {
            attempts.Add(("overwrite", Cmd($"copy /y nul \"{tool}\"")));
            attempts.Add(("rename", Cmd($"ren \"{tool}\" renamed.exe")));
            attempts.Add(("delete", Cmd($"del /f /q \"{tool}\"") == 0 && !File.Exists(tool) ? 0 : 1));
            ownAttempt = Assert.Throws<IOException>(() => File.OpenWrite(tool).Dispose());
        };
        var launcher = new AppContainerLauncher(fixture.Options, fixture.Record, fixture.Journal.Clock, native);

        IContainedProcess process = await launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), "pinned-tool.exe", "check-grant", "--file", tool), Ct);
        await using (process)
        {
            process.StandardInput.Close();
            await process.Completion;

            Assert.Equal(3, attempts.Count);
            Assert.All(attempts, static attempt => Assert.True(attempt.ExitCode != 0, $"another process could {attempt.What} the pinned executable"));
            Assert.Equal(SharingViolation, ownAttempt!.HResult);
            Assert.Equal(before, await File.ReadAllBytesAsync(tool, Ct));
            Assert.Equal(new Sha256Digest(SHA256.HashData(before)), process.Receipt.ExecutableSha256);
            Assert.Equal(tool, process.Receipt.ExecutablePath, StringComparer.OrdinalIgnoreCase);

            // §7.8 step 1 (revision 13, S-P2-25): the receipt names the file by its volume and file id, and its size.
            Assert.Equal<long?>(before.Length, process.Receipt.ExecutableSize);
            using SafeFileHandle reopened = File.OpenHandle(tool);
            (ulong volumeSerial, UInt128 fileId) = Windows.Paths.NtFile.Identity(reopened);
            Assert.Equal<ulong?>(volumeSerial, process.Receipt.ExecutableVolumeSerial);
            Assert.Equal<UInt128?>(fileId, process.Receipt.ExecutableFileId);
        }

        // The pin ends with the launch: the file is an ordinary file again.
        File.Delete(tool);
    }

    [Theory]
    [InlineData(ContainmentTier.ReadOnly)]
    [InlineData(ContainmentTier.Write)]
    public async Task A_program_that_exists_only_in_the_workspace_or_the_working_directory_is_not_found(ContainmentTier tier)
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        SessionId session = fixture.NewSession();
        await fixture.RunAsync(ContainmentFixture.Request(grant, tier, session, "cmd.exe", "/c", "ver"));
        string scratch = Path.Combine(fixture.Options.DataRoot, "sessions", session.ToString(), SessionScratch.DirectoryName(tier, ContainerRole.Tier));
        File.Copy(ProbeToolchain.ProbePath, Path.Combine(grant.RootPath, "onlyhere.exe"));
        File.Copy(ProbeToolchain.ProbePath, Path.Combine(scratch, "onlyhere.exe"));

        ContainmentException bare = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(grant, tier, session, "onlyhere.exe", "env")));
        ContainmentException withoutExtension = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(grant, tier, session, "onlyhere", "env")));
        ContainmentException relative = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(grant, tier, session, @".\onlyhere.exe", "env")));

        Assert.Equal(ErrorCodes.ExecutableNotFound, bare.Code);
        Assert.Equal(ErrorCodes.ExecutableNotFound, withoutExtension.Code);
        Assert.Equal(ErrorCodes.LaunchRequestInvalid, relative.Code);
    }

    [Fact]
    public async Task A_workspace_binary_named_by_its_full_path_runs_in_the_write_tier_and_never_in_the_read_only_tier()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string built = Path.Combine(grant.RootPath, "built.exe");
        File.Copy(ProbeToolchain.ProbePath, built);

        ContainmentException readOnly = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.ReadOnly, fixture.NewSession(), built, "env")));
        RunResult write = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), built, "env"));

        Assert.Equal(ErrorCodes.ExecutableRefused, readOnly.Code);
        Assert.Equal(ErrorClass.Policy, readOnly.Class);
        Assert.True(write.Exit.ExitCode == 0, write.Error);
        Assert.Equal(new Sha256Digest(SHA256.HashData(await File.ReadAllBytesAsync(built, Ct))), write.Receipt.ExecutableSha256);
    }

    [Fact]
    public async Task An_executable_reached_through_a_link_is_refused()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string link = Path.Combine(fixture.NewDirectory("links"), "system");
        TestWorkspace.CreateJunction(link, Environment.GetFolderPath(Environment.SpecialFolder.System));
        try
        {
            ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(
                async () => await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), Path.Combine(link, "cmd.exe"), "/c", "ver")));

            Assert.Equal(ErrorCodes.ExecutableRefused, error.Code);
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public async Task An_executable_someone_is_writing_is_refused_and_a_drive_is_not_an_executable()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        string busy = Path.Combine(grant.RootPath, "busy.exe");
        File.Copy(ProbeToolchain.ProbePath, busy);
        ContainmentException refused;
        await using (var writer = new FileStream(busy, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            // The pin shares the file for reading only, so it cannot be taken while a writer is there: what
            // would be hashed could still change.
            refused = await Assert.ThrowsAsync<ContainmentException>(
                async () => await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), busy, "env")));
        }

        ContainmentException drive = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), Path.GetPathRoot(grant.RootPath)!, "env")));
        RunResult afterwards = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), busy, "env"));

        Assert.Equal(ErrorCodes.ExecutableRefused, refused.Code);
        Assert.Equal(ErrorCodes.ExecutableNotFound, drive.Code);
        Assert.True(afterwards.Exit.ExitCode == 0, afterwards.Error);
    }

    /// <summary>Copies the probe into a directory of its own and grants that directory as a toolchain.</summary>
    private static async Task<string> InstallToolAsync(ContainmentFixture fixture, WorkspaceGrant grant, string name)
    {
        string directory = fixture.NewDirectory("tools");
        string tool = Path.Combine(directory, name);
        File.Copy(ProbeToolchain.ProbePath, tool);
        await fixture.Store.GrantToolchainAsync(grant.WorkspaceId, directory, Ct);
        return tool;
    }

    private static int Cmd(string command)
    {
        var start = new ProcessStartInfo("cmd.exe", "/c " + command)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode;
    }
}
