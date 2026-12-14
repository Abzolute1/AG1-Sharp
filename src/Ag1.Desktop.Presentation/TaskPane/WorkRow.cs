using System.Globalization;
using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// A worker or a background task in the session panel (plan revision 89, design notes C34): what it is,
/// its state in words, and how long it has run. The panel moves <see cref="Trail"/> on once a second while it runs.
/// </summary>
public sealed partial class WorkRow : ObservableObject
{
    /// <summary>The kind of a worker.</summary>
    public const string Worker = "worker";

    /// <summary>The kind of a background task.</summary>
    public const string Task = "task";

    /// <summary>A line of the panel.</summary>
    /// <param name="kind"><see cref="Worker"/> or <see cref="Task"/>.</param>
    /// <param name="id">Its id, as the Host formats it.</param>
    /// <param name="label">What it is: a worker's profile and objective, a task's command.</param>
    /// <param name="state">One of <see cref="WorkStates"/>.</param>
    /// <param name="startedUtc">When it started.</param>
    /// <param name="exitCode">A task's exit code, once it exited.</param>
    public WorkRow(string kind, string id, string label, string state, DateTimeOffset startedUtc, int? exitCode = null)
    {
        Kind = kind;
        Id = id;
        Label = label;
        State = state;
        StartedUtc = startedUtc;
        ExitCode = exitCode;
    }

    /// <summary>A worker or a task.</summary>
    public string Kind { get; }

    /// <summary>Its id.</summary>
    public string Id { get; }

    /// <summary>What it is.</summary>
    public string Label { get; }

    /// <summary>Its state, one of <see cref="WorkStates"/>.</summary>
    public string State { get; }

    /// <summary>When it started.</summary>
    public DateTimeOffset StartedUtc { get; }

    /// <summary>A task's exit code, once it exited.</summary>
    public int? ExitCode { get; }

    /// <summary>What the line says at its right: the time it has run while it runs, else its end in words.</summary>
    [ObservableProperty]
    public partial string Trail { get; private set; } = string.Empty;

    /// <summary>Whether it runs, so that its stop is offered.</summary>
    public bool IsRunning => string.Equals(State, WorkStates.Running, StringComparison.Ordinal);

    /// <summary>Whether it ended well, so that its line carries the check mark: done, or exited with 0; never a failed, stopped or waiting one (row D-P8-124).</summary>
    public bool Succeeded => State switch
    {
        WorkStates.Done => true,
        WorkStates.Exited => ExitCode is 0,
        _ => false,
    };

    /// <summary>Whether its stop is offered (C34, C39): a running worker or background task.</summary>
    public bool CanStop => IsRunning;

    /// <summary>The automation id of its stop.</summary>
    public string StopId => "details.work.stop." + Id;

    /// <summary>The name of its stop.</summary>
    public string StopName => "Stop " + Label + " now";

    /// <summary>The automation id of its line.</summary>
    public string LineId => "details.work." + Id;

    /// <summary>A worker from <c>work.read</c>.</summary>
    public static WorkRow Of(WorkerBody worker)
    {
        ArgumentNullException.ThrowIfNull(worker);
        string profile = worker.Profile.Length > 0 ? char.ToUpperInvariant(worker.Profile[0]) + worker.Profile[1..] : "Worker";
        return new WorkRow(Worker, worker.Id, worker.Objective.Length > 0 ? profile + " · " + worker.Objective : profile, worker.State, worker.StartedUtc);
    }

    /// <summary>A background task from <c>work.read</c>.</summary>
    public static WorkRow Of(BackgroundTaskBody task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return new WorkRow(Task, task.Id, task.Command.Length > 0 ? task.Command : "Background job", task.State, task.StartedUtc, task.ExitCode);
    }

    /// <summary>Says the trail as it reads at <paramref name="now"/>.</summary>
    public void Tick(DateTimeOffset now) => Trail = TrailAt(now);

    /// <summary>The trail at <paramref name="now"/>: the time it has run while it runs, else its end in words.</summary>
    public string TrailAt(DateTimeOffset now) => State switch
    {
        WorkStates.Running => Clock(now - StartedUtc),
        WorkStates.Exited => ExitCode is 0 ? "Done" : string.Create(CultureInfo.CurrentCulture, $"Exited {ExitCode}"),
        WorkStates.Done => "Done",
        WorkStates.Failed => "Failed",
        WorkStates.Cancelled => "Stopped",
        WorkStates.Suspended => "Waiting",
        _ => "Unknown",
    };

    /// <summary>A running time as <c>0:42</c>, <c>3:10</c> or <c>1:02:05</c>.</summary>
    public static string Clock(TimeSpan elapsed)
    {
        TimeSpan time = elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
        return time.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalMinutes}:{time.Seconds:00}");
    }
}
