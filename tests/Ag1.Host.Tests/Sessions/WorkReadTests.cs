using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// <c>work.read</c> (plan revision 89, design notes C34): a session's background task, started by the model
/// in the contained tool host, listed by an <c>automation</c> connection with the command the model gave and its state.
/// </summary>
public sealed class WorkReadTests
{
    [Fact]
    public async Task A_background_task_is_listed_running_with_its_command_and_a_session_without_work_lists_none()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        string script = HostBench.Script(
            ModelScript.Call(("c1", "job", """{"action":"start","command":"Start-Sleep 600"}""")),
            ModelScript.Say("Started."));
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace.WorkspaceId, script, "autonomous"));
        SessionInfoBody idle = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace.WorkspaceId, null, "autonomous"));
        await owner.PromptAsync(session.SessionId, "Start it.");
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        WorkBody work = await automation.CallAsync<WorkReadBody, WorkBody>(UiMethods.WorkRead, new WorkReadBody(session.SessionId));
        WorkBody none = await automation.CallAsync<WorkReadBody, WorkBody>(UiMethods.WorkRead, new WorkReadBody(idle.SessionId));

        BackgroundTaskBody task = Assert.Single(work.Tasks);
        Assert.Equal(("Start-Sleep 600", WorkStates.Running), (task.Command, task.State));
        Assert.StartsWith("job_", task.Id, StringComparison.Ordinal);
        Assert.Null(task.EndedUtc);
        Assert.Empty(work.Workers);
        Assert.Empty(none.Tasks);
        Assert.Empty(none.Workers);

        // C34: a worker that does not run is not stopped.
        WorkStopResultBody notRunning = await automation.CallAsync<WorkStopBody, WorkStopResultBody>(UiMethods.WorkStop, new WorkStopBody(session.SessionId, WorkKinds.Worker, "sub_0000000000000000000000000000dead"));
        Assert.False(notRunning.Stopped);
    }

    [Theory]
    [InlineData("autonomous")]
    [InlineData("full-access")]
    public async Task A_running_background_task_is_stopped_at_once_its_exit_recorded_and_a_second_stop_finds_it_ended(string mode)
    {
        // C39: the process tree ends in the contained tool host, and the session, with no turn running, records the exit at once.
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        string script = HostBench.Script(
            ModelScript.Call(("c1", "job", """{"action":"start","command":"Write-Output 'watching'; Start-Sleep 600"}""")),
            ModelScript.Say("Started."));
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace.WorkspaceId, script, mode));
        await owner.PromptAsync(session.SessionId, "Start it.");
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        _ = await automation.SubscribeAsync();
        BackgroundTaskBody task = Assert.Single((await automation.CallAsync<WorkReadBody, WorkBody>(UiMethods.WorkRead, new WorkReadBody(session.SessionId))).Tasks);

        Task<WorkStopResultBody> stop = automation.CallAsync<WorkStopBody, WorkStopResultBody>(UiMethods.WorkStop, new WorkStopBody(session.SessionId, WorkKinds.Task, task.Id));
        // Bounded, so that a stop that ends nothing fails here instead of holding the run.
        await automation.WaitForAsync<JournalEventBody>(UiMethods.JournalEvent, static one => string.Equals(one.Type, EventTypes.JobExited, StringComparison.Ordinal)).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        BackgroundTaskBody ended = Assert.Single((await automation.CallAsync<WorkReadBody, WorkBody>(UiMethods.WorkRead, new WorkReadBody(session.SessionId))).Tasks);
        WorkStopResultBody again = await automation.CallAsync<WorkStopBody, WorkStopResultBody>(UiMethods.WorkStop, new WorkStopBody(session.SessionId, WorkKinds.Task, task.Id));
        Assert.True((await stop).Stopped);
        Assert.Equal((task.Id, WorkStates.Exited), (ended.Id, ended.State));
        Assert.NotNull(ended.EndedUtc);
        Assert.NotEqual(0, ended.ExitCode);
        Assert.False(again.Stopped);
    }
}
