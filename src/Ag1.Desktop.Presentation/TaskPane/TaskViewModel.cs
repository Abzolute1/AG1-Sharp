using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Channels;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// A session's goal, todo list, task notes and focus (plan revision 78, design notes C23), as the
/// Host's <c>task.read</c> gives them, read again whenever the session's journal grows by a <c>goal.*</c>, <c>todo.*</c> or
/// <c>task.*</c> event. It folds nothing of its own.
/// </summary>
public sealed partial class TaskViewModel : ObservableObject, IAsyncDisposable
{
    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;
    private readonly SessionId _sessionId;
    private readonly string _stream;
    private readonly CancellationTokenSource _life = new();
    private readonly Channel<bool> _rereads = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly Task _rereading;
    private readonly Task _outputs;

    public TaskViewModel(HostConnection connection, IUiDispatcher ui, string sessionId)
    {
        _connection = connection;
        _ui = ui;
        _sessionId = Ag1.Domain.Ids.SessionId.Parse(sessionId);
        _stream = StreamId.ForSession(_sessionId).ToString();
        Journal = new JournalViewModel(connection, ui, _sessionId);
        Inspector = new EventInspector(connection, ui);
        Plan = new PlanPane(connection, ui, _sessionId);
        Review = new ReviewCard(connection, ui, _sessionId);
        Work = new WorkList(connection, ui, _sessionId);
        Context = new ContextPanel(connection, ui, _sessionId);
        Goal = new Goals.GoalTracker(connection, ui, _sessionId);
        Outputs = new OutputList(connection, ui, _sessionId);
        _ = Context.LoadAsync(_life.Token);
        _outputs = Outputs.RunAsync(_life.Token);
        _rereads.Writer.TryWrite(true);
        _rereading = RereadLoopAsync(_life.Token);
    }

    /// <summary>The session's journal for the Context and History tabs (C24), read when one of them first opens.</summary>
    public JournalViewModel Journal { get; }

    /// <summary>The event the Advanced tab shows (C26), read when the user chooses one in History.</summary>
    public EventInspector Inspector { get; }

    /// <summary>The plan the Plans tab shows (C26), read when the user asks for one.</summary>
    public PlanPane Plan { get; }

    /// <summary>What waits for the owner's review of the goal (C29), read again with the task.</summary>
    public ReviewCard Review { get; }

    /// <summary>The session's workers and background tasks (C34).</summary>
    public WorkList Work { get; }

    /// <summary>The session's latest goal, its state, budgets and checks (row D-P8-87).</summary>
    public Goals.GoalTracker Goal { get; }

    /// <summary>What the session's last request held, and its working memory (Session-v11's Context section).</summary>
    public ContextPanel Context { get; }

    /// <summary>What the session produced: its files, pictures and drawings (row D-P8-118).</summary>
    public OutputList Outputs { get; }

    /// <summary>The todo list in its order.</summary>
    public ObservableCollection<TodoLine> Todos { get; } = [];

    /// <summary>The active task notes.</summary>
    public ObservableCollection<NoteLine> Notes { get; } = [];

    /// <summary>The active goal's objective; empty without a goal.</summary>
    [ObservableProperty]
    public partial string Objective { get; private set; } = string.Empty;

    /// <summary>The active goal's phase in words; empty without a goal.</summary>
    [ObservableProperty]
    public partial string Phase { get; private set; } = string.Empty;

    /// <summary>The focus in words, its parts on lines of their own; empty when none was set.</summary>
    [ObservableProperty]
    public partial string Focus { get; private set; } = string.Empty;

    /// <summary>The one quiet line under the header (C23); empty when there is neither a goal nor a todo list.</summary>
    [ObservableProperty]
    public partial string Strip { get; private set; } = string.Empty;

    /// <summary>Whether the strip shows.</summary>
    public bool HasStrip => Strip.Length > 0;

    /// <summary>Whether the todo list has items.</summary>
    public bool HasTodos => Todos.Count > 0;

    /// <summary>Whether there are active notes.</summary>
    public bool HasNotes => Notes.Count > 0;

    /// <summary>Whether a focus was set.</summary>
    public bool HasFocus => Focus.Length > 0;

    /// <summary>Whether the session has an active goal.</summary>
    public bool HasGoal => Objective.Length > 0;

    /// <summary>What the Task tab says when there is nothing to show.</summary>
    public bool IsEmpty => !HasGoal && Todos.Count == 0 && Notes.Count == 0 && Focus.Length == 0;

    /// <summary>One event of the subscription; called on the connection's reading thread.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        Journal.OnEvent(envelope);
        Context.OnEvent(envelope);
        Goal.OnEvent(envelope);
        Outputs.OnEvent(envelope);
        if (string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal)
            && IpcBody.Decode<JournalEventBody>(envelope.Body) is { } stored
            && string.Equals(stored.Stream, _stream, StringComparison.Ordinal)
            && IsTaskEvent(stored.Type))
        {
            _rereads.Writer.TryWrite(true);
        }
        else if (string.Equals(envelope.Method, UiMethods.Resync, StringComparison.Ordinal))
        {
            _rereads.Writer.TryWrite(true);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _rereads.Writer.TryComplete();
        await _life.CancelAsync().ConfigureAwait(false);
        await Goal.DisposeAsync().ConfigureAwait(false);
        try
        {
            await _rereading.ConfigureAwait(false);
            await _outputs.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }

        _life.Dispose();
    }

    /// <summary>Whether a journal event's type changes what <c>task.read</c> says.</summary>
    internal static bool IsTaskEvent(string type) =>
        type.StartsWith("goal.", StringComparison.Ordinal) || type.StartsWith("todo.", StringComparison.Ordinal) || type.StartsWith("task.", StringComparison.Ordinal) || type.StartsWith("plan.", StringComparison.Ordinal)
        || type.StartsWith("subagent.", StringComparison.Ordinal) || type.StartsWith("job.", StringComparison.Ordinal);

    /// <summary>A goal's phase in words.</summary>
    internal static string PhaseWords(string phase) => phase switch
    {
        "draft" => "Starting",
        "planning" => "Planning",
        "planSubmitted" => "Plan ready for review",
        "executing" => "Working",
        "verifying" => "Checking",
        "committing" => "Finishing",
        "reviewRequired" => "Needs your review",
        "stalled" => "Stalled",
        _ => phase,
    };

    /// <summary>The strip's line: the goal, its phase and the list's progress; else the list's progress and its item in hand.</summary>
    internal static string StripOf(TaskBody task)
    {
        int done = task.Todos.Count(static item => string.Equals(item.Status, "done", StringComparison.Ordinal));
        int counted = task.Todos.Count(static item => !string.Equals(item.Status, "cancelled", StringComparison.Ordinal));
        string progress = counted == 0 ? string.Empty : string.Create(CultureInfo.CurrentCulture, $"{done}/{counted}");
        if (task.Goal is { } goal)
        {
            return string.Join(" · ", new[] { goal.Objective, PhaseWords(goal.Phase), progress }.Where(static part => part.Length > 0));
        }

        if (counted == 0)
        {
            return string.Empty;
        }

        string? doing = task.Todos.FirstOrDefault(static item => string.Equals(item.Status, "inProgress", StringComparison.Ordinal))?.Text;
        return doing is null ? "Todo " + progress : "Todo " + progress + " · " + doing;
    }

    private void Show(TaskBody task)
    {
        Objective = task.Goal?.Objective ?? string.Empty;
        Phase = task.Goal is { } goal ? PhaseWords(goal.Phase) : string.Empty;
        Focus = task.Focus is { } focus
            ? string.Join("\n", new[] { ("Objective", focus.Objective), ("Phase", focus.Phase), ("Subgoal", focus.Subgoal), ("Next", focus.NextAction) }.Where(static part => part.Item2 is { Length: > 0 }).Select(static part => part.Item1 + ": " + part.Item2))
            : string.Empty;
        Todos.Clear();
        foreach (TaskTodoBody item in task.Todos)
        {
            Todos.Add(new TodoLine(item.Text, item.Status));
        }

        Notes.Clear();
        foreach (TaskNoteBody note in task.Notes)
        {
            Notes.Add(new NoteLine(note.Kind, note.Statement));
        }

        Strip = StripOf(task);
        OnPropertyChanged(nameof(HasStrip));
        OnPropertyChanged(nameof(HasGoal));
        OnPropertyChanged(nameof(HasTodos));
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(HasFocus));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private static async Task Refused(Func<Task> read)
    {
        try
        {
            await read().ConfigureAwait(false);
        }
        catch (HostCallException)
        {
            // The Host refused this read; what it showed stays, and the next change reads again.
        }
    }

    private async Task RereadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (await _rereads.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _rereads.Reader.TryRead(out _);

                // Each read stands alone: one the Host refuses leaves the others to be read (a Host without one of them).
                await Refused(async () =>
                {
                    TaskBody task = await _connection.CallAsync<TaskReadBody, TaskBody>(UiMethods.TaskRead, new TaskReadBody(_sessionId), cancellationToken).ConfigureAwait(false);
                    _ui.Post(() => Show(task));
                }).ConfigureAwait(false);
                await Refused(() => Review.ReadAsync(cancellationToken)).ConfigureAwait(false);
                await Refused(() => Work.ReadAsync(cancellationToken)).ConfigureAwait(false);
            }
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The connection ended or the session closed; the shell shows which.
        }
    }
}
