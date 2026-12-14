using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Native;
using Ag1.Security.Windows.Profiles;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Design spec §7.8, "fail closed": when the operating system refuses a step of a launch, the step raises a
/// containment error that names the call; nothing carries on with a job that was not limited or a token that was
/// not read. The refusals are provoked with valid handles of the wrong kind and with names the system rejects.
/// </summary>
public sealed class FailClosedTests : IDisposable
{
    private const string InvalidHandle = "failed with error 6 ";

    private readonly string _directory = TestManifest.CreateFolder("ag1s-failclosed-");
    private readonly SafeFileHandle _notAJob;

    public FailClosedTests() => _notAJob = OpenFile("not-a-job");

    public void Dispose()
    {
        _notAJob.Dispose();
        TestManifest.DeleteFolder(_directory);
    }

    [Fact]
    public void A_job_that_cannot_be_limited_read_or_terminated_is_a_containment_error()
    {
        JobLimits limits = JobLimits.For(ResourceCaps.DefaultFor(ContainmentTier.ReadOnly));

        ContainmentException set = Assert.Throws<ContainmentException>(() => JobObjects.SetLimits(_notAJob, limits));
        ContainmentException query = Assert.Throws<ContainmentException>(() => JobObjects.QueryLimits(_notAJob));
        ContainmentException accounting = Assert.Throws<ContainmentException>(() => JobObjects.QueryAccounting(_notAJob));
        ContainmentException terminate = Assert.Throws<ContainmentException>(() => JobObjects.Terminate(_notAJob));

        Assert.Equal(ErrorCodes.ContainmentSetupFailed, set.Code);
        Assert.Equal(ErrorCodes.ContainmentSetupFailed, query.Code);
        Assert.Equal(ErrorCodes.ContainmentSetupFailed, accounting.Code);
        Assert.Equal(ErrorCodes.ContainmentCleanupFailed, terminate.Code);
        Assert.StartsWith("SetInformationJobObject(", set.Message, StringComparison.Ordinal);
        Assert.StartsWith("QueryInformationJobObject(", query.Message, StringComparison.Ordinal);
        Assert.StartsWith("TerminateJobObject ", terminate.Message, StringComparison.Ordinal);
        Assert.All((ContainmentException[])[set, query, accounting, terminate], static error =>
        {
            Assert.Contains(InvalidHandle, error.Message, StringComparison.Ordinal);
            Assert.Equal(ErrorClass.Containment, error.Class);
        });
    }

    [Fact]
    public void A_token_or_a_job_membership_that_cannot_be_read_is_a_verification_error()
    {
        using var noJob = new SafeFileHandle(nint.Zero, ownsHandle: false);
        using SafeFileHandle self = PInvoke.GetCurrentProcess_SafeHandle();

        ContainmentException notAProcess = Assert.Throws<ContainmentException>(() => TokenReader.Read(_notAJob, noJob));
        ContainmentException notAJob = Assert.Throws<ContainmentException>(() => TokenReader.Read(self, _notAJob));

        Assert.Equal(ErrorCodes.ContainmentVerificationFailed, notAProcess.Code);
        Assert.StartsWith("OpenProcessToken ", notAProcess.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.ContainmentVerificationFailed, notAJob.Code);
        Assert.StartsWith("IsProcessInJob ", notAJob.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_thread_that_cannot_be_resumed_is_a_containment_error()
    {
        using SafeFileHandle notAProcess = OpenFile("not-a-process");
        using SafeFileHandle notAThread = OpenFile("not-a-thread");
        using var process = new SuspendedProcess(notAProcess, notAThread, pid: 0);

        ContainmentException error = Assert.Throws<ContainmentException>(() => new Win32ProcessNative().Resume(process));

        Assert.Equal(ErrorCodes.ContainmentSetupFailed, error.Code);
        Assert.StartsWith("ResumeThread ", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a sid")]
    [InlineData("S-1-15-3-")]
    public void A_sid_the_system_does_not_accept_is_a_containment_error(string text)
    {
        ContainmentException parsed = Assert.Throws<ContainmentException>(() => SafeSid.Parse(text));
        ContainmentException container = Assert.Throws<ContainmentException>(() => new NativeCapabilities(text, []));
        ContainmentException capability = Assert.Throws<ContainmentException>(() => new NativeCapabilities("S-1-15-2-1", ["S-1-15-3-1", text]));

        Assert.All((ContainmentException[])[parsed, container, capability], static error =>
        {
            Assert.Equal(ErrorCodes.ContainmentSetupFailed, error.Code);
            Assert.StartsWith("ConvertStringSidToSid ", error.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_profile_name_the_system_does_not_accept_is_a_containment_error_and_registers_nothing()
    {
        // Longer than the 64 characters a profile name may have. Should the system ever accept it, the name
        // still carries the product's prefix, so it would be found and removed like any other.
        string name = CapabilityNames.Prefix + "ws." + new string('f', 80);
        try
        {
            ContainmentException created = Assert.Throws<ContainmentException>(() => AppContainerProfile.Ensure(name));
            ContainmentException asked = Assert.Throws<ContainmentException>(() => AppContainerProfile.Exists(name));

            Assert.Equal(ErrorCodes.ContainmentProfileFailed, created.Code);
            Assert.Equal(ErrorCodes.ContainmentProfileFailed, asked.Code);
            Assert.Contains(name, created.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(name, ContainmentMaintenance.RegisteredProfiles(), StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            if (ContainmentMaintenance.RegisteredProfiles().Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                AppContainerProfile.Delete(name);
            }
        }
    }

    [Fact]
    public async Task A_launch_whose_job_cannot_be_created_starts_nothing()
    {
        var native = new InterceptingNative();
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(native);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        int createdBefore = native.Created;
        native.FailCreateJob = true;

        ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.Launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), "cmd.exe", "/c", "ver"), TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.ContainmentSetupFailed, error.Code);
        Assert.Equal(createdBefore, native.Created);
    }

    [Fact]
    public async Task When_the_job_cannot_be_terminated_closing_its_handle_still_ends_a_child_that_failed_verification()
    {
        var native = new InterceptingNative();
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync(native);
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        int resumedBefore = native.Resumed;
        native.AlterToken = static facts => facts with { InJob = false };
        native.FailTerminate = true;

        ContainmentException error = await Assert.ThrowsAsync<ContainmentException>(
            async () => await fixture.Launcher.LaunchAsync(ContainmentFixture.Request(grant, ContainmentTier.Write, fixture.NewSession(), ProbeToolchain.ProbePath, "hang"), TestContext.Current.CancellationToken));

        // The failed verification is what the caller hears about, not the failed termination; and the child,
        // which was never resumed, is gone because its job is kill-on-close.
        Assert.Equal(ErrorCodes.ContainmentVerificationFailed, error.Code);
        Assert.Equal(resumedBefore, native.Resumed);
        Assert.True(Processes.WaitUntilGone(native.Pid!.Value, TimeSpan.FromSeconds(2)));
        native.FailTerminate = false;
        native.AlterToken = null;
    }

    [Fact]
    public void This_process_itself_is_not_contained_and_the_production_layout_is_under_local_app_data()
    {
        TokenFacts own = ContainmentMaintenance.ReadOwnToken();
        ContainmentOptions options = ContainmentOptions.ForCurrentUser(@"C:\somewhere\contained\ag1s-probe.exe", @"C:\somewhere");

        Assert.False(own.IsAppContainer);
        Assert.Null(own.ContainerSid);
        Assert.Empty(own.CapabilitySids);
        Assert.False(own.IsElevated);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AG1Sharp"), options.DataRoot);
        Assert.Equal(ContainmentOptions.SystemSearchDirectories(), options.SearchDirectories);
        Assert.Equal(@"C:\somewhere\contained\ag1s-probe.exe", options.ProbeExecutable);
        Assert.Equal(@"C:\somewhere", options.Installation);
        Assert.Contains(Environment.SystemDirectory, options.SearchDirectories, StringComparer.OrdinalIgnoreCase);
    }

    private SafeFileHandle OpenFile(string name) =>
        File.OpenHandle(Path.Combine(_directory, name), FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
}
