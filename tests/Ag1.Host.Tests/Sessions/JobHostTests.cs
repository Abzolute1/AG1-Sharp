using System.Diagnostics;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// A background job through the contained tool host (design spec P4.4 contract 15; plan revision 51, J2, J3): its
/// intent is journaled before its process exists, and the end-of-call sweep of a later <c>shell</c> command, which
/// ends whatever that command left behind, spares the job, which runs in a job object of its own.
/// </summary>
public sealed class JobHostTests
{
    [Fact]
    public async Task A_job_outlives_the_sweep_of_a_later_command_in_the_contained_tool_host()
    {
        await using HostBench bench = await HostBench.StartAsync();
        WorkspaceGrant workspace = await bench.GrantAsync(bench.NewDirectory());
        TestClient owner = await bench.ConnectAsync();
        string script = HostBench.Script(
            ModelScript.Call(("c1", "job", """{"action":"start","command":"Start-Sleep 600"}""")),
            ModelScript.Call(("c2", "shell", """{"command":"Write-Output 'swept'"}""")),
            ModelScript.Say("Done."));
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace.WorkspaceId, script, "autonomous"));

        TurnResultBody result = await owner.PromptAsync(session.SessionId, "Start it.");

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        JobIntent intent = Assert.Single(events.OfType<JobIntent>());
        JobRunning running = Assert.Single(events.OfType<JobRunning>());
        Assert.Equal(intent.JobId, running.JobId);
        Assert.True(events.ToList().IndexOf(intent) < events.ToList().IndexOf(running));
        Assert.Contains(events.OfType<OpSucceeded>(), succeeded => events.OfType<OpProposed>().Any(proposed => proposed.OperationId == succeeded.OperationId && proposed.Kind is "shell"));
        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        using Process job = Process.GetProcessById(running.Pid);
        Assert.False(job.HasExited);
    }
}
