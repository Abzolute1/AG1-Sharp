using System.Runtime.InteropServices;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Network;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;
using Microsoft.Win32.SafeHandles;
using Windows.Wdk.Storage.FileSystem;
using Windows.Win32;
using Windows.Win32.Security;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.JobObjects;
using Windows.Win32.System.StationsAndDesktops;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>Verify the native calls used to identify volumes, jobs and window stations. All resources are private or borrowed.</summary>
public sealed class NativeBoundaryTests
{
    [Fact]
    public unsafe void Missing_and_truncated_desktop_access_lists_are_rejected_before_a_descriptor_is_read()
    {
        ContainmentException missing = Assert.Throws<ContainmentException>(() => WindowObjectAccess.Snapshot(default, null, "test desktop"));
        Assert.Equal(ErrorCodes.ContainmentSetupFailed, missing.Code);
        ContainmentException shortList = Assert.Throws<ContainmentException>(static () =>
        {
            ACL list = new() { AclSize = 1 };
            byte descriptor = 0;
            _ = WindowObjectAccess.Snapshot(new PSECURITY_DESCRIPTOR(&descriptor), &list, "test desktop");
        });
        Assert.Equal(ErrorCodes.ContainmentSetupFailed, shortList.Code);
    }

    [Fact]
    public unsafe void Reading_the_current_station_borrows_its_handle_and_stays_within_the_reported_name_buffer()
    {
        // Never release the process's own station. The wrapper holds no ownership.
        using var station = new CloseWindowStationSafeHandle((nint)PInvoke.GetProcessWindowStation().Value, ownsHandle: false);
        Assert.False(station.IsInvalid);
        string name = WindowObjectAccess.Name(station);
        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.False(PInvoke.GetUserObjectInformation(station, USER_OBJECT_INFORMATION_INDEX.UOI_NAME, Span<byte>.Empty, out uint needed));
        Assert.Equal((name.Length + 1) * sizeof(char), (int)needed);
        byte[] buffer = new byte[needed];
        Assert.True(PInvoke.GetUserObjectInformation(station, USER_OBJECT_INFORMATION_INDEX.UOI_NAME, buffer, out uint actual));
        Assert.Equal(needed, actual);
        Assert.True(MemoryMarshal.Cast<byte, char>(buffer.AsSpan())[..^1].SequenceEqual(name));
        Assert.False(station.IsClosed);
    }

    [Fact]
    public void The_volume_bound_to_an_open_file_matches_the_workspace_file_system()
    {
        using var folder = new TestWorkspace();
        string path = Path.Combine(folder.Root, "volume check Ω.txt");
        File.WriteAllText(path, "volume");
        using SafeFileHandle handle = File.OpenHandle(path);
        string volume = NtFile.FileSystemName(handle);
        Assert.False(string.IsNullOrWhiteSpace(volume));
        Span<char> name = stackalloc char[128];
        Assert.True(PInvoke.GetVolumeInformationByHandle(handle, default, out _, out uint maxComponent, out _, name));
        Assert.True(maxComponent >= Path.GetFileName(path).Length);
        Assert.Equal(volume, new string(name[..name.IndexOf('\0')]));
        Assert.Equal((false, 6L), NtFile.Standard(handle));
    }

    [Fact]
    public void Kill_on_close_is_visible_in_exactly_one_complete_native_job_record()
    {
        using SafeFileHandle job = JobObjects.Create();
        JobObjects.KillOnClose(job);
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION record = default;
        Span<byte> span = MemoryMarshal.AsBytes(new Span<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(ref record));
        Assert.False(PInvoke.QueryInformationJobObject(job, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, span[..1], out _));
        Assert.True(PInvoke.QueryInformationJobObject(job, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, span, out uint bytes));
        Assert.Equal((uint)span.Length, bytes);
        Assert.Equal(JOB_OBJECT_LIMIT.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, record.BasicLimitInformation.LimitFlags & JOB_OBJECT_LIMIT.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE);
    }

    [Fact]
    public unsafe void Variable_length_records_use_the_native_element_width_and_reject_overflow()
    {
        // These structures end in one element. A larger allocation must grow by the width of each extra element.
        Check(sizeof(FILE_NAME_INFO), sizeof(char), FILE_NAME_INFO.SizeOf);
        Check(sizeof(FILE_FULL_DIR_INFO), sizeof(char), FILE_FULL_DIR_INFO.SizeOf);
        Check(sizeof(FILE_ID_EXTD_DIR_INFO), sizeof(char), FILE_ID_EXTD_DIR_INFO.SizeOf);
        Check(sizeof(FILE_RENAME_INFORMATION), sizeof(char), FILE_RENAME_INFORMATION.SizeOf);
        Check(sizeof(TOKEN_GROUPS), sizeof(SID_AND_ATTRIBUTES), TOKEN_GROUPS.SizeOf);

        static void Check(int first, int width, Func<int, int> size)
        {
            Assert.Equal(first, size(0));
            Assert.Equal(first, size(1));
            Assert.Equal(first + (width * 255), size(256));
            Assert.Throws<ArgumentOutOfRangeException>(() => size(-1));
            Assert.Throws<OverflowException>(() => size(int.MaxValue));
        }
    }

    [Fact]
    public void A_missing_cost_or_an_unrestricted_connection_does_not_hide_a_roaming_or_over_limit_flag()
    {
        Assert.False(MeteredConnection.Billable(null));
        Assert.False(MeteredConnection.Billable(0));
        Assert.False(MeteredConnection.Billable(1));
        Assert.True(MeteredConnection.Billable(2));
        Assert.True(MeteredConnection.Billable(4));
        Assert.True(MeteredConnection.Billable(0x10001));
        Assert.True(MeteredConnection.Billable(0x40001));
        // Network List Manager availability varies. Probing twice must leave the calling thread usable.
        _ = MeteredConnection.IsMetered();
        _ = MeteredConnection.IsMetered();
    }

    [Fact]
    public void A_file_handle_is_never_mistaken_for_a_job_or_a_process()
    {
        string path = Path.GetTempFileName();
        try
        {
            using SafeFileHandle ordinary = File.OpenHandle(path);
            using SafeFileHandle empty = JobObjects.Create();
            AssertSetupFailure(() => JobObjects.QueryExtendedLimits(ordinary));
            AssertSetupFailure(() => JobObjects.QueryLimits(ordinary));
            AssertSetupFailure(() => JobObjects.KillOnClose(ordinary));
            AssertSetupFailure(() => JobObjects.Assign(empty, ordinary));
            ContainmentException cleanup = Assert.Throws<ContainmentException>(() => JobObjects.Terminate(ordinary));
            Assert.Equal(ErrorCodes.ContainmentCleanupFailed, cleanup.Code);
            Assert.True(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }

        static void AssertSetupFailure(Action act) =>
            Assert.Equal(ErrorCodes.ContainmentSetupFailed, Assert.Throws<ContainmentException>(act).Code);
    }
}
