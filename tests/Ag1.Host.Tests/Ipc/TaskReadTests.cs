using Ag1.Contracts.Ipc;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// <c>task.read</c> (plan revision 78, design notes C23): a session's goal from its row, and its todo
/// list, active notes and focus as the Kernel folds them, read-only and open to <c>automation</c>.
/// </summary>
public sealed class TaskReadTests
{
    [Fact]
    public async Task The_todo_list_the_active_notes_and_the_focus_are_read_as_the_kernel_folds_them()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(
                ("t1", "todo", """{"op":"add","text":"Read the notes."}"""),
                ("t2", "todo", """{"op":"add","text":"Write a summary."}"""),
                ("t3", "task_state", """{"op":"add","kind":"decision","statement":"Summarise in five lines.","reason":"The owner reads on a phone."}"""),
                ("t4", "task_state", """{"op":"set_focus","objective":"Summarise the notes","next_action":"Read the notes."}""")),
            ModelScript.Say("Planned.")));
        // task_state is shown to a session with a goal (row D-P8-102), so the notes are written in the turn that starts one.
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Plan the summary", ["five lines"]));
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);

        TaskBody task = await automation.CallAsync<TaskReadBody, TaskBody>(UiMethods.TaskRead, new TaskReadBody(session.SessionId));

        Assert.Equal("Plan the summary", task.Goal!.Objective);
        Assert.Equal([("Read the notes.", "open"), ("Write a summary.", "open")], task.Todos.Select(static item => (item.Text, item.Status)));
        Assert.Equal(("decision", "Summarise in five lines."), (Assert.Single(task.Notes).Kind, task.Notes[0].Statement));
        Assert.Equal(("Summarise the notes", "Read the notes."), (task.Focus!.Objective, task.Focus.NextAction));
    }

    [Fact]
    public async Task An_active_goal_is_read_with_its_objective_and_phase_and_a_session_without_work_is_empty()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One.")));
        SessionInfoBody quiet = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Unused.")));
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session.SessionId, "Tidy the notes", ["nothing breaks"]));

        TaskBody task = await owner.CallAsync<TaskReadBody, TaskBody>(UiMethods.TaskRead, new TaskReadBody(session.SessionId));
        TaskBody empty = await owner.CallAsync<TaskReadBody, TaskBody>(UiMethods.TaskRead, new TaskReadBody(quiet.SessionId));

        Assert.Equal("Tidy the notes", task.Goal!.Objective);
        Assert.Contains("nothing breaks", task.Goal.Criteria, StringComparison.Ordinal);
        Assert.Equal("executing", task.Goal.Phase);
        Assert.Equal((null, 0, 0, null), (empty.Goal, empty.Todos.Count, empty.Notes.Count, empty.Focus));
        Assert.Equal("AG1-JRN-016", (await Assert.ThrowsAsync<HostCallException>(() => owner.CallAsync<TaskReadBody, TaskBody>(UiMethods.TaskRead, new TaskReadBody(Ag1.Domain.Ids.SessionId.Parse("ses_0000000000000000000000000000dead"))))).Code);
    }

    [Fact]
    public void A_long_text_is_cut_and_never_between_the_halves_of_a_pair()
    {
        Assert.Equal(TaskLimits.MaxTextLength, TaskReader.Cut(new string('a', TaskLimits.MaxTextLength + 5)).Length);
        string pair = new string('a', TaskLimits.MaxTextLength - 1) + "\U0001F600";
        Assert.Equal(TaskLimits.MaxTextLength - 1, TaskReader.Cut(pair + "b").Length);
        Assert.Equal("short", TaskReader.Cut("short"));
    }
}
