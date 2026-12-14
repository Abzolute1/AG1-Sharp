using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// A session's workers and background tasks for the session panel (plan revision 89, design notes C34), as
/// <c>work.read</c> gives them, read again on the session's <c>subagent.*</c> and <c>job.*</c> events.
/// </summary>
public sealed partial class WorkList : ObservableObject
{
    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;
    private readonly SessionId _sessionId;

    public WorkList(HostConnection connection, IUiDispatcher ui, SessionId sessionId)
    {
        _connection = connection;
        _ui = ui;
        _sessionId = sessionId;
    }

    /// <summary>The session's workers.</summary>
    public ObservableCollection<WorkRow> Workers { get; } = [];

    /// <summary>The session's background tasks.</summary>
    public ObservableCollection<WorkRow> Tasks { get; } = [];

    /// <summary>Whether it has any worker, so that their section is shown.</summary>
    [ObservableProperty]
    public partial bool HasWorkers { get; private set; }

    /// <summary>Whether it has any background task, so that their section is shown.</summary>
    [ObservableProperty]
    public partial bool HasTasks { get; private set; }

    /// <summary>How many workers run, for the section's heading; empty when none does.</summary>
    [ObservableProperty]
    public partial string WorkersRunning { get; private set; } = string.Empty;

    /// <summary>How many tasks run, for the section's heading; empty when none does.</summary>
    [ObservableProperty]
    public partial string TasksRunning { get; private set; } = string.Empty;

    /// <summary>Whether anything runs, so that the panel redraws the running times.</summary>
    public bool AnyRunning => Workers.Concat(Tasks).Any(static row => row.IsRunning);

    /// <summary>Moves every line's trail on to <paramref name="now"/>.</summary>
    public void Tick(DateTimeOffset now)
    {
        foreach (WorkRow row in Workers.Concat(Tasks))
        {
            row.Tick(now);
        }
    }

    /// <summary>Stops <paramref name="row"/> at once, then reads the session's work again (C34; a background task since C39).</summary>
    public async Task StopAsync(WorkRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.CanStop)
        {
            return;
        }

        try
        {
            await _connection.CallAsync<WorkStopBody, WorkStopResultBody>(UiMethods.WorkStop, new WorkStopBody(_sessionId, string.Equals(row.Kind, WorkRow.Task, StringComparison.Ordinal) ? WorkKinds.Task : WorkKinds.Worker, row.Id), cancellationToken).ConfigureAwait(false);
            _ui.Post(() => Notice = string.Empty);
        }
        catch (HostCallException refused)
        {
            // A stop the Host refused is said in the panel; it never ends the app (C39).
            _ui.Post(() => Notice = HostRefusals.Words(refused, row.Label + " was not stopped."));
        }

        await ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Why the last stop was not taken; empty when it was.</summary>
    [ObservableProperty]
    public partial string Notice { get; private set; } = string.Empty;

    /// <summary>Reads the session's work from the Host.</summary>
    public async Task ReadAsync(CancellationToken cancellationToken)
    {
        WorkBody work = await _connection.CallAsync<WorkReadBody, WorkBody>(UiMethods.WorkRead, new WorkReadBody(_sessionId), cancellationToken).ConfigureAwait(false);
        _ui.Post(() => Show(work));
    }

    /// <summary>Shows what <c>work.read</c> gave.</summary>
    public void Show(WorkBody work)
    {
        ArgumentNullException.ThrowIfNull(work);
        Replace(Workers, work.Workers.Select(WorkRow.Of));
        Replace(Tasks, work.Tasks.Select(WorkRow.Of));
        Tick(TimeProvider.System.GetUtcNow());
        HasWorkers = Workers.Count > 0;
        HasTasks = Tasks.Count > 0;
        WorkersRunning = RunningText(Workers);
        TasksRunning = RunningText(Tasks);
    }

    private static string RunningText(IEnumerable<WorkRow> rows) =>
        rows.Count(static row => row.IsRunning) is var running and > 0 ? running.ToString(System.Globalization.CultureInfo.CurrentCulture) + " running" : string.Empty;

    private static void Replace(ObservableCollection<WorkRow> shown, IEnumerable<WorkRow> rows)
    {
        shown.Clear();
        foreach (WorkRow row in rows)
        {
            shown.Add(row);
        }
    }
}
