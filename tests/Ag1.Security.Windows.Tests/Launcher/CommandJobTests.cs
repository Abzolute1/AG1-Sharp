using System.Text;
using Ag1.Domain.Containment;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Tests.Support;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// Audit 2026-12-02, C6: the commands a contained process starts run together in a job nested in its own, with that job's
/// limits less the tool host's reserve, read back before any command runs; so a command at its limit leaves the tool host
/// what it needs. The tool host's contained tests show it inside a real tier.
/// </summary>
[Collection(InheritableHandles.Name)]
public sealed class CommandJobTests
{
    private const long Gibibyte = 1L << 30;
    private const long Mebibyte = 1L << 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(2 * Gibibyte, 64, (2 * Gibibyte) - (512 * Mebibyte), 56)]
    [InlineData(4 * Gibibyte, 256, (4 * Gibibyte) - (512 * Mebibyte), 248)]
    [InlineData(Gibibyte, 16, 768 * Mebibyte, 12)]
    [InlineData(64 * Mebibyte, 1, 48 * Mebibyte, 1)]
    public void The_commands_hold_the_tiers_limits_less_the_tool_hosts_reserve(long memory, int processes, long commandsMemory, int commandsProcesses)
    {
        var outer = new ExtendedLimits(ExtendedLimits.KillOnJobClose | ExtendedLimits.JobMemory | ExtendedLimits.ActiveProcess | ExtendedLimits.DieOnUnhandledException, memory, processes);

        ExtendedLimits commands = ExtendedLimits.ForCommands(outer, processorCount: 16);

        Assert.Equal(new ExtendedLimits(ExtendedLimits.KillOnJobClose | ExtendedLimits.DieOnUnhandledException | ExtendedLimits.JobMemory | ExtendedLimits.ActiveProcess, commandsMemory, commandsProcesses), commands);
        Assert.Equal(commandsMemory, ResourceCaps.CommandsMemoryBytes(memory));
        Assert.Equal(commandsProcesses, ResourceCaps.CommandsProcesses(processes));
    }

    [Theory]
    [InlineData(256, 1, 64)]
    [InlineData(256, 4, 64)]
    [InlineData(256, 8, 128)]
    [InlineData(256, 16, 248)]
    [InlineData(256, int.MaxValue, 248)]
    [InlineData(64, 2, 56)]
    [InlineData(16, 4, 12)]
    [InlineData(1, 1, 1)]
    public void A_smaller_process_budget_preserves_every_tighter_job_limit(int outerCount, int processors, int expected)
    {
        var outer = new ExtendedLimits(ExtendedLimits.ActiveProcess | ExtendedLimits.JobMemory, 4 * Gibibyte, outerCount);
        ExtendedLimits commands = ExtendedLimits.ForCommands(outer, processors);

        Assert.Equal(expected, commands.ActiveProcesses);
        Assert.Equal(expected, ResourceCaps.CommandsProcesses(outerCount, processors));
        Assert.Equal(ResourceCaps.CommandsMemoryBytes(outer.JobMemoryBytes), commands.JobMemoryBytes);
        Assert.Equal(ResourceCaps.CommandsProcesses(outerCount, Environment.ProcessorCount), ExtendedLimits.ForCommands(outer).ActiveProcesses);
    }

    [Fact]
    public void A_limit_the_outer_job_does_not_have_the_commands_do_not_have_either()
    {
        Assert.Equal(
            new ExtendedLimits(ExtendedLimits.KillOnJobClose | ExtendedLimits.DieOnUnhandledException, 0, 0),
            ExtendedLimits.ForCommands(new ExtendedLimits(0, 0, 0)));
        Assert.Equal(
            new ExtendedLimits(ExtendedLimits.KillOnJobClose | ExtendedLimits.DieOnUnhandledException | ExtendedLimits.JobMemory, ResourceCaps.CommandsMemoryBytes(4 * Gibibyte), 0),
            ExtendedLimits.ForCommands(new ExtendedLimits(ExtendedLimits.JobMemory, 4 * Gibibyte, 0)));
    }

    [Fact]
    public void The_commands_job_is_made_with_its_limits_and_they_read_back_as_set()
    {
        var outer = new ExtendedLimits(ExtendedLimits.KillOnJobClose | ExtendedLimits.JobMemory | ExtendedLimits.ActiveProcess, 4 * Gibibyte, 256);

        using SafeFileHandle job = CommandJob.Create(outer);

        Assert.Equal(ExtendedLimits.ForCommands(outer), JobObjects.QueryExtendedLimits(job));
    }

    [Fact]
    public async Task Every_command_runs_in_the_commands_job_and_one_of_its_own_job_in_that_job_too()
    {
        using ChildCommand plain = ChildCommand.Start(ProbeToolchain.ProbePath, "\"" + ProbeToolchain.ProbePath + "\" hang", Path.GetTempPath());
        using ChildCommand own = ChildCommand.StartInOwnJob(ProbeToolchain.ProbePath, "\"" + ProbeToolchain.ProbePath + "\" hang", Path.GetTempPath());
        try
        {
            await ReadPidAsync(plain);
            await ReadPidAsync(own);

            Assert.True(InJob(plain.ProcessId, CommandJob.Shared), "the command is not in the commands' job");
            Assert.True(InJob(own.ProcessId, CommandJob.Shared), "the command of its own job is not in the commands' job");
        }
        finally
        {
            plain.Terminate();
            own.Terminate();
            await plain.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
            await own.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
        }
    }

    private static bool InJob(int pid, SafeFileHandle job)
    {
        using SafeFileHandle process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        Assert.False(process.IsInvalid, $"process {pid} could not be opened");
        return PInvoke.IsProcessInJob(process, job, out BOOL inside) && inside;
    }

    private static async Task ReadPidAsync(ChildCommand command)
    {
        using var output = new StreamReader(command.Output, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 256, leaveOpen: true);
        Assert.StartsWith("PID ", await output.ReadLineAsync(Ct), StringComparison.Ordinal);
    }
}
