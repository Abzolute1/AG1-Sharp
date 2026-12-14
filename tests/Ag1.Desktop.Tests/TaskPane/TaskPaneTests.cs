using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The task strip and the Task tab (plan revision 78, design notes C23): what <c>task.read</c> says,
/// read again when the session's journal grows by a task event, against a real Host; and the strip's words, from bodies
/// written here as test data.
/// </summary>
public sealed class TaskPaneTests
{
    private const int TestTimeoutMs = 120_000;

    [Fact(Timeout = TestTimeoutMs)]
    public async Task The_pane_shows_the_todo_list_and_reads_it_again_when_the_model_adds_to_it()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("t1", "todo", """{"op":"add","text":"Read the notes."}"""), ("t2", "todo", """{"op":"add","text":"Write a summary."}""")),
            ModelScript.Say("Planned."),
            ModelScript.Call(("t3", "todo", """{"op":"add","text":"Ask the owner."}""")),
            ModelScript.Say("Added.")));
        await owner.PromptAsync(session.SessionId, "Plan it.");
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal));
        TaskViewModel pane = shell.TaskPane!;

        await InlineUi.UntilAsync(pane, static view => view.Todos.Count == 2, TestContext.Current.CancellationToken);
        Assert.Equal(("Todo 0/2", true, false, false), (pane.Strip, pane.HasTodos, pane.HasGoal, pane.IsEmpty));
        Assert.Equal(["Not started: Read the notes.", "Not started: Write a summary."], pane.Todos.Select(static item => item.AccessibleName), StringComparer.Ordinal);

        await owner.PromptAsync(session.SessionId, "One more.");
        await InlineUi.UntilAsync(pane, static view => view.Todos.Count == 3, TestContext.Current.CancellationToken);
        Assert.Equal("Todo 0/3", pane.Strip);
    }

    [Fact]
    public void The_strip_says_the_goal_its_phase_and_the_lists_progress_or_the_list_and_its_item_in_hand()
    {
        TaskTodoBody[] todos = [new("One.", "done"), new("Two.", "inProgress"), new("Three.", "open"), new("Gone.", "cancelled")];

        Assert.Equal("Tidy the notes · Working · 1/3", TaskViewModel.StripOf(new TaskBody(todos, [], new TaskGoalBody("Tidy the notes", "executing", "nothing breaks"))));
        Assert.Equal("Tidy the notes · Needs your review", TaskViewModel.StripOf(new TaskBody([], [], new TaskGoalBody("Tidy the notes", "reviewRequired", string.Empty))));
        Assert.Equal("Todo 1/3 · Two.", TaskViewModel.StripOf(new TaskBody(todos, [])));
        Assert.Equal("Todo 0/1", TaskViewModel.StripOf(new TaskBody([new("Three.", "open")], [])));
        Assert.Equal(string.Empty, TaskViewModel.StripOf(new TaskBody([new("Gone.", "cancelled")], [])));
        Assert.Equal(string.Empty, TaskViewModel.StripOf(new TaskBody([], [])));
    }

    [Theory]
    [InlineData("planning", "Planning")]
    [InlineData("planSubmitted", "Plan ready for review")]
    [InlineData("executing", "Working")]
    [InlineData("verifying", "Checking")]
    [InlineData("committing", "Finishing")]
    [InlineData("reviewRequired", "Needs your review")]
    [InlineData("stalled", "Stalled")]
    [InlineData("draft", "Starting")]
    [InlineData("somethingNew", "somethingNew")]
    public void A_phase_is_said_in_words(string phase, string words) => Assert.Equal(words, TaskViewModel.PhaseWords(phase));

    [Theory]
    [InlineData("todo.added", true)]
    [InlineData("task.focus_set", true)]
    [InlineData("goal.executing", true)]
    [InlineData("plan.accepted", true)]
    [InlineData("turn.started", false)]
    [InlineData("op.succeeded", false)]
    public void Only_task_events_ask_for_a_read(string type, bool asks) => Assert.Equal(asks, TaskViewModel.IsTaskEvent(type));

    [Fact]
    public void Items_and_notes_are_said_in_words()
    {
        Assert.Equal(("In progress: Two.", false), (new TodoLine("Two.", "inProgress").AccessibleName, new TodoLine("Two.", "inProgress").IsSettled));
        Assert.Equal(("Done", true), (new TodoLine("x", "done").StatusWords, new TodoLine("x", "done").IsSettled));
        Assert.Equal(("Dropped", true), (new TodoLine("x", "cancelled").StatusWords, new TodoLine("x", "cancelled").IsSettled));
        Assert.Equal("Decision: Use five lines.", new NoteLine("decision", "Use five lines.").AccessibleName);
        Assert.Equal(string.Empty, new NoteLine(string.Empty, "x").KindWord);
    }
}
