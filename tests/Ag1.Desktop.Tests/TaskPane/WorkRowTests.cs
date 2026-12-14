using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.TaskPane;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The session panel's workers and background tasks (plan revision 89, design notes C34): each line says
/// what it is, and at its right the time it has run while it runs, else its end in words; never in colour.
/// </summary>
public sealed class WorkRowTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_line_says_what_it_is_and_how_long_it_has_run_or_how_it_ended()
    {
        WorkRow worker = WorkRow.Of(new WorkerBody("sub_1", "explore", "Find the dated notes", WorkStates.Running, Start));
        WorkRow task = WorkRow.Of(new BackgroundTaskBody("job_1", "npm run watch", WorkStates.Running, Start));
        WorkRow unnamed = WorkRow.Of(new BackgroundTaskBody("job_2", string.Empty, WorkStates.Exited, Start, Start.AddMinutes(1), ExitCode: 2));

        Assert.Equal(("Explore · Find the dated notes", WorkRow.Worker, true), (worker.Label, worker.Kind, worker.IsRunning));
        Assert.Equal(("npm run watch", WorkRow.Task), (task.Label, task.Kind));
        Assert.Equal(("Background job", false), (unnamed.Label, unnamed.IsRunning));
        Assert.Equal("0:42", worker.TrailAt(Start.AddSeconds(42)));
        Assert.Equal("3:10", task.TrailAt(Start.AddSeconds(190)));
        Assert.Equal("1:02:05", task.TrailAt(Start.AddSeconds(3725)));
        Assert.Equal("0:00", task.TrailAt(Start.AddSeconds(-5)));
        Assert.Equal("Exited 2", unnamed.TrailAt(Start.AddHours(1)));
        Assert.Equal("details.work.job_1", task.LineId);

        task.Tick(Start.AddSeconds(61));
        Assert.Equal("1:01", task.Trail);

        // C34, C39: a running worker or background task offers its stop; one that has ended does not.
        Assert.Equal((true, true, false), (worker.CanStop, task.CanStop, unnamed.CanStop));
        Assert.Equal(("details.work.stop.sub_1", "Stop Explore · Find the dated notes now"), (worker.StopId, worker.StopName));
    }

    [Theory]
    [InlineData(WorkStates.Done, "Done")]
    [InlineData(WorkStates.Failed, "Failed")]
    [InlineData(WorkStates.Cancelled, "Stopped")]
    [InlineData(WorkStates.Suspended, "Waiting")]
    [InlineData(WorkStates.Unknown, "Unknown")]
    public void A_line_that_does_not_run_says_its_end_in_words(string state, string trail)
    {
        Assert.Equal(trail, WorkRow.Of(new WorkerBody("sub_1", string.Empty, string.Empty, state, Start)).TrailAt(Start.AddHours(1)));
        Assert.Equal("Worker", WorkRow.Of(new WorkerBody("sub_1", string.Empty, string.Empty, state, Start)).Label);
        Assert.Equal("Done", WorkRow.Of(new BackgroundTaskBody("job_1", "x", WorkStates.Exited, Start, ExitCode: 0)).TrailAt(Start));
    }

    [Theory]
    [InlineData(WorkStates.Done, true)]
    [InlineData(WorkStates.Running, false)]
    [InlineData(WorkStates.Failed, false)]
    [InlineData(WorkStates.Cancelled, false)]
    [InlineData(WorkStates.Suspended, false)]
    [InlineData(WorkStates.Unknown, false)]
    public void Only_a_line_that_ended_well_carries_the_check_mark(string state, bool mark)
    {
        // Row D-P8-124: the owner saw a check mark beside "Failed".
        Assert.Equal(mark, WorkRow.Of(new WorkerBody("sub_1", string.Empty, string.Empty, state, Start)).Succeeded);
        Assert.True(WorkRow.Of(new BackgroundTaskBody("job_1", "x", WorkStates.Exited, Start, ExitCode: 0)).Succeeded);
        Assert.False(WorkRow.Of(new BackgroundTaskBody("job_2", "x", WorkStates.Exited, Start, ExitCode: 2)).Succeeded);
    }
}
