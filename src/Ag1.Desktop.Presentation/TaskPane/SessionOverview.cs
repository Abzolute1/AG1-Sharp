using System.Globalization;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// The session panel's overview (plan revision 87, design notes C32): what the window already holds about
/// the selected session, said in a few lines. Every value is re-displayed from what the Host listed or recorded; nothing is
/// computed that the Host decides.
/// </summary>
public sealed partial class SessionOverview : ObservableObject
{
    /// <summary>The run state's kind, for its glyph: <c>running</c>, <c>attention</c>, <c>stalled</c>, <c>idle</c> or <c>closed</c>.</summary>
    [ObservableProperty]
    public partial string StateKind { get; private set; } = "idle";

    /// <summary>The run state in words.</summary>
    [ObservableProperty]
    public partial string StateWords { get; private set; } = string.Empty;

    /// <summary>The workspace's folder, or its name when the list does not hold it.</summary>
    [ObservableProperty]
    public partial string Workspace { get; private set; } = string.Empty;

    /// <summary>The model the Host's sessions talk to, or that there is none.</summary>
    [ObservableProperty]
    public partial string Model { get; private set; } = string.Empty;

    /// <summary>The session's mode, and whether it is its own or the policy's.</summary>
    [ObservableProperty]
    public partial string Mode { get; private set; } = string.Empty;

    /// <summary>
    /// The panel's one quiet line when the session has taken in content from outside its folder (the Host's taint); empty otherwise. The
    /// access rules act on it; the title bar never shows it.
    /// </summary>
    [ObservableProperty]
    public partial string Trust { get; private set; } = string.Empty;

    /// <summary>What <see cref="Trust"/> says of a session that has taken in content from outside its folder.</summary>
    public const string OutsideWords = "This session has taken in content from outside its folder.";

    /// <summary>Whether the session has taken in untrusted input, for the line's emphasis.</summary>
    [ObservableProperty]
    public partial bool Untrusted { get; private set; }

    /// <summary>The goal's phase and its todo progress, or that there is no goal.</summary>
    [ObservableProperty]
    public partial string Goal { get; private set; } = string.Empty;

    /// <summary>How full the last compiled context was, from 0 to 1; 0 when none was recorded.</summary>
    [ObservableProperty]
    public partial double ContextFill { get; private set; }

    /// <summary>The last compiled context's tokens against what they are measured by, or that none was recorded.</summary>
    [ObservableProperty]
    public partial string ContextWords { get; private set; } = string.Empty;

    /// <summary>How full the last compiled context was, as a whole percentage (C33); empty when none was recorded.</summary>
    [ObservableProperty]
    public partial string ContextPercent { get; private set; } = string.Empty;


    /// <summary>Whether a context was recorded, so that its bar is shown.</summary>
    [ObservableProperty]
    public partial bool HasContext { get; private set; }

    /// <summary>The Environment section's folder: its name (<c>notes</c>); empty for a session with no folder.</summary>
    [ObservableProperty]
    public partial string FolderName { get; private set; } = string.Empty;

    /// <summary>Where the folder is, after its name in the muted grey: <c>· C:\Users\you</c>.</summary>
    [ObservableProperty]
    public partial string FolderParent { get; private set; } = string.Empty;

    /// <summary>The folder's Git branch, as the Host lists it for the session (<c>session.list</c>); empty when it is not a repository.</summary>
    [ObservableProperty]
    public partial string Branch { get; private set; } = string.Empty;

    /// <summary>Lines the session's changes add: <c>+18</c>; empty with no changes.</summary>
    [ObservableProperty]
    public partial string ChangesAdded { get; private set; } = string.Empty;

    /// <summary>Lines they remove: <c>−5</c>.</summary>
    [ObservableProperty]
    public partial string ChangesRemoved { get; private set; } = string.Empty;

    /// <summary>How many files: <c>· 2 files</c>.</summary>
    [ObservableProperty]
    public partial string ChangesFiles { get; private set; } = string.Empty;

    /// <summary>Whether the session changed any file.</summary>
    [ObservableProperty]
    public partial bool HasChanges { get; private set; }

    /// <summary>The changes in words, for a screen reader.</summary>
    [ObservableProperty]
    public partial string ChangesWords { get; private set; } = string.Empty;

    /// <summary>Says what the session changed, from its turns' receipts.</summary>
    public void ShowChanges(IReadOnlyCollection<Conversation.ChangeRow> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        HasChanges = changes.Count > 0;
        int added = changes.Sum(static change => change.Added ?? 0);
        int removed = changes.Sum(static change => change.Removed ?? 0);
        ChangesAdded = HasChanges ? "+" + added.ToString(CultureInfo.CurrentCulture) : string.Empty;
        ChangesRemoved = HasChanges ? "−" + removed.ToString(CultureInfo.CurrentCulture) : string.Empty;
        ChangesFiles = changes.Count == 1 ? "· 1 file" : string.Create(CultureInfo.CurrentCulture, $"· {changes.Count} files");
        ChangesWords = HasChanges ? string.Create(CultureInfo.CurrentCulture, $"{changes.Count} {(changes.Count == 1 ? "file" : "files")} changed, {added} lines added, {removed} removed") : "No changes";
    }

    /// <summary>The whole overview in one line, for a screen reader.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; private set; } = string.Empty;

    /// <summary>Says what the window holds about <paramref name="session"/> now.</summary>
    /// <param name="session">The selected session; null when none is.</param>
    /// <param name="workspaces">The granted workspaces, as <c>workspace.list</c> gave them.</param>
    /// <param name="inUse">The profile in use, as <c>model.list</c> gave it; null when there is none or it was not read.</param>
    /// <param name="policyMode">The policy's mode as the wire spells it; empty when it was not read.</param>
    /// <param name="task">The session's goal and todo list; null when they were not read.</param>
    /// <param name="lastContext">The last compiled request, as the journal recorded it; null when none was read.</param>
    public void Show(SessionItem? session, IEnumerable<WorkspaceRow> workspaces, ModelCard? inUse, string policyMode, TaskViewModel? task, ContextRow? lastContext)
    {
        ArgumentNullException.ThrowIfNull(workspaces);
        if (session is null)
        {
            StateKind = "idle";
            StateWords = Workspace = Model = Mode = Trust = Goal = ContextWords = ContextPercent = AccessibleName = FolderName = FolderParent = Branch = string.Empty;
            Untrusted = HasContext = false;
            ContextFill = 0;
            return;
        }

        (StateKind, StateWords) = State(session);
        string folder = session.WorkspacePath.TrimEnd('\\', '/');
        FolderName = folder.Length > 0 ? Path.GetFileName(folder) : session.WorkspaceName;
        FolderParent = folder.Length > 0 && Path.GetDirectoryName(folder) is { Length: > 0 } parent ? "· " + parent : string.Empty;
        Branch = session.Facts.BranchLine;
        Workspace = workspaces.FirstOrDefault(row => string.Equals(row.WorkspaceId, session.WorkspaceId, StringComparison.Ordinal))?.RootPath
            ?? (session.WorkspaceName.Length > 0 ? session.WorkspaceName : session.WorkspaceId);
        Model = inUse is null ? "No model in use" : inUse.ShownModel + (inUse.Profile.Local ? " · on this machine" : " · " + inUse.Profile.Id);
        Mode = session.Mode is { } own ? ModeName(own) : (policyMode.Length > 0 ? ModeName(policyMode) + " · the policy's" : "The policy's");
        Untrusted = session.Tainted;
        Trust = session.Tainted ? OutsideWords : string.Empty;
        Goal = GoalLine(task);
        (HasContext, ContextFill, ContextWords) = ContextLine(lastContext, inUse);
        ContextPercent = HasContext ? string.Create(CultureInfo.InvariantCulture, $"{Math.Round(ContextFill * 100):0}%") : string.Empty;
        AccessibleName = string.Join(
            "; ",
            new[] { StateWords, "workspace " + Workspace, "model " + Model, "mode " + Mode, Trust, Goal, ContextWords }.Where(static part => part.Length > 0));
    }

    /// <summary>A mode's name as the wire spells it, in words.</summary>
    public static string ModeName(string mode) => mode switch
    {
        "interactive" => "Interactive",
        "autonomous" => "Autonomous",
        "read-only" => "Read only",
        _ => mode,
    };

    private static (string Kind, string Words) State(SessionItem session) => session switch
    {
        { IsClosed: true } => ("closed", "Closed"),
        { Run: "running" } => ("running", "Running"),
        { Run: "needsApproval" } => ("attention", "Needs your approval"),
        { Run: "reviewRequired" } => ("attention", "Waits for your review"),
        { Run: "stalled" } => ("stalled", "Stalled"),
        { IsPaused: true } => ("idle", SessionItem.PausedWords),
        _ => ("idle", "Idle"),
    };

    private static string GoalLine(TaskViewModel? task)
    {
        if (task is null || !task.HasGoal)
        {
            return "No goal";
        }

        string phase = task.Phase.Length > 0 ? char.ToUpperInvariant(task.Phase[0]) + task.Phase[1..] : "Goal";
        int done = task.Todos.Count(static todo => string.Equals(todo.Status, "done", StringComparison.Ordinal));
        return task.Todos.Count == 0
            ? phase
            : string.Create(CultureInfo.InvariantCulture, $"{phase} · {done} of {task.Todos.Count} done");
    }

    private static (bool Has, double Fill, string Words) ContextLine(ContextRow? last, ModelCard? inUse)
    {
        if (last?.Report is not { } report)
        {
            return (false, 0, "No context compiled yet");
        }

        long measure = inUse?.Profile.ContextWindow ?? report.Target;
        if (measure <= 0)
        {
            return (false, 0, "No context compiled yet");
        }

        double fill = Math.Clamp((double)report.TokensAfter / measure, 0, 1);
        string against = inUse is null ? "of the working target" : "of the context window";
        return (true, fill, string.Create(CultureInfo.InvariantCulture, $"{report.TokensAfter:N0} of {measure:N0} tokens {against}"));
    }
}
