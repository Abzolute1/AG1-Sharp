using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Ag1.Cli;
using Ag1.Cli.Setup;

namespace Ag1.Setup;

/// <summary>
/// The setup window's state: which page is shown, each step of the install as <see cref="SetupRun"/> reports it, whether a cancel is
/// still honoured, and, at the end, what was changed and what to do. The install is <c>ag1s setup install</c>'s own code, run on a
/// worker thread; what it reports reaches this model through <c>post</c>, which runs it on the window's thread.
/// </summary>
internal sealed class SetupWindowModel : INotifyPropertyChanged
{
    private static readonly SetupStep[] Order = Enum.GetValues<SetupStep>();

    private readonly ISetupMachine _machine;
    private readonly Action<Action> _post;
    private readonly Func<ISetupProgress, ISetupProgress>? _watch;
    private readonly Func<SetupFacts>? _recheck;
    private CancellationTokenSource? _cancel;
    private SetupStep? _current;
    private bool _staged;
    private bool _placed;
    private int _copied;

    /// <summary>A model on the welcome page, for <paramref name="machine"/>.</summary>
    /// <param name="machine">The machine installed on: the user's own, or a fake or a sandbox in tests and pictures.</param>
    /// <param name="facts">What the welcome says, read from that machine.</param>
    /// <param name="post">Runs an update on the window's thread.</param>
    /// <param name="watch">Wraps what the install reports before the model sees it; the sandbox's pacing, otherwise null.</param>
    /// <param name="recheck">Reads the facts again, for the welcome's "Try again" once the programs it named are closed.</param>
    public SetupWindowModel(ISetupMachine machine, SetupFacts facts, Action<Action> post, Func<ISetupProgress, ISetupProgress>? watch = null, Func<SetupFacts>? recheck = null)
    {
        _machine = machine;
        _post = post;
        _watch = watch;
        _recheck = recheck;
        Facts = facts;
        Steps = [.. Order.Select(static step => new StepRow(step, TitleOf(step)))];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The welcome's facts.</summary>
    public SetupFacts Facts
    {
        get;
        private set => Set(ref field, value);
    }

    /// <summary>Every step of the install, in order.</summary>
    public IReadOnlyList<StepRow> Steps { get; }

    /// <summary>The page shown.</summary>
    public SetupPage Page
    {
        get;
        private set => Set(ref field, value);
    }

    /// <summary>Whether the install may start: nothing blocks it, no AG1 program runs from the installation, and it is not under way.</summary>
    public bool CanInstall => Facts.Ready && Page is SetupPage.Welcome or SetupPage.Failed;

    /// <summary>Whether a cancel is honoured now: on the welcome, and during the install until the new version is swapped in.</summary>
    public bool CanCancel
    {
        get;
        private set => Set(ref field, value);
    } = true;

    /// <summary>Whether a cancel was asked for and the install has not yet stopped.</summary>
    public bool Cancelling
    {
        get;
        private set => Set(ref field, value);
    }

    /// <summary>A line under the steps: why a cancel cannot be honoured now, or that one came too late. Empty when there is none.</summary>
    public string Note
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>The page's heading.</summary>
    public string Heading => Page switch
    {
        SetupPage.Installing => Facts.Existing ? "Updating AG1 Sharp" : "Installing AG1 Sharp",
        SetupPage.Done => Facts.Existing ? "AG1 Sharp is up to date" : "AG1 Sharp is installed",
        SetupPage.Failed => "Setup could not finish",
        SetupPage.Cancelled => "Setup was cancelled",
        _ => Facts.Existing ? "Update AG1 Sharp" : "Install AG1 Sharp",
    };

    /// <summary>The step a failure stopped at.</summary>
    public SetupStep? FailedStep
    {
        get;
        private set => Set(ref field, value);
    }

    /// <summary>Why it failed, in setup's own words.</summary>
    public string Reason
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>What the install changed on the machine before it stopped, or in all, one sentence each; empty when nothing was.</summary>
    public IReadOnlyList<string> Changes
    {
        get;
        private set => Set(ref field, value);
    } = [];

    /// <summary>What to do next, after a failure or a cancel.</summary>
    public string Advice
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Whether the install put the folder on the <c>PATH</c> this time (a terminal opened before it does not see it).</summary>
    public bool PathAdded { get; private set; }

    /// <summary>
    /// Whether the install stopped (failed or cancelled) after it began copying and before the new version was swapped in: the copied
    /// files were then removed with the staging folder, and the installation was not touched.
    /// </summary>
    public bool CopyRemoved => Page is SetupPage.Failed or SetupPage.Cancelled && _staged && !_placed;

    /// <summary>The installed desktop, which "Open AG1" starts.</summary>
    public string DesktopPath => Path.Combine(Facts.Layout.InstallDirectory, Contracts.Ipc.HostEnvironment.DesktopExecutable);

    /// <summary>Reads the facts again on the welcome: after the user closed the programs it named, or freed some room.</summary>
    public void Recheck()
    {
        if (_recheck is null || Page != SetupPage.Welcome)
        {
            return;
        }

        Facts = _recheck();
        Raise(nameof(CanInstall));
        Raise(nameof(Heading));
    }

    /// <summary>
    /// Runs the install to its end and shows how it ended: done, failed (with the step, the reason and what was changed) or cancelled
    /// (with what is left). It does nothing while an install is under way or when the welcome found a blocker.
    /// </summary>
    public async Task InstallAsync()
    {
        if (!CanInstall)
        {
            return;
        }

        foreach (StepRow row in Steps)
        {
            (row.State, row.Detail) = (StepState.Waiting, string.Empty);
        }

        (_current, _staged, _placed, _copied, FailedStep, Reason, Advice, Changes, Note, Cancelling, CanCancel, PathAdded) = (null, false, false, 0, null, string.Empty, string.Empty, [], string.Empty, false, true, false);
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        Page = SetupPage.Installing;
        Raise(nameof(CanInstall));
        Raise(nameof(Heading));

        var output = new KeptOutput();
        ISetupProgress sink = new Sink(this);
        var run = new SetupRun(_machine, output, Facts.Version, _watch?.Invoke(sink) ?? sink);
        try
        {
            int exit = await Task.Run(() => run.InstallAsync(cancel.Token), CancellationToken.None).ConfigureAwait(true);
            if (exit == ExitCodes.Success)
            {
                Finish(SetupPage.Done);
            }
            else
            {
                Fail(output.Errors);
            }
        }
        catch (OperationCanceledException)
        {
            Finish(SetupPage.Cancelled);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            Fail(error.Message);
        }
        finally
        {
            _cancel = null;
        }
    }

    /// <summary>
    /// Asks the install to stop. Honoured at the next safe point while <see cref="CanCancel"/>; past it, the install finishes and
    /// <see cref="Note"/> says why. Answers false when there is no install to stop (the window may then close).
    /// </summary>
    public bool Cancel()
    {
        if (Page != SetupPage.Installing || _cancel is null)
        {
            return false;
        }

        if (!CanCancel)
        {
            Note = "The new version is going in place and being registered; stopping now would leave that half done. It finishes in a moment.";
            return true;
        }

        Cancelling = true;
        Note = "Stopping at the next safe point…";
        _cancel.Cancel();
        return true;
    }

    /// <summary>The words of a step's title.</summary>
    public static string TitleOf(SetupStep step) => step switch
    {
        SetupStep.CheckWindows => "Check this PC",
        SetupStep.VerifyPayload => "Verify the release",
        SetupStep.CopyFiles => "Copy and check the new files",
        SetupStep.AllowContained => "Let contained tools read their folder",
        SetupStep.PlaceFiles => "Put the new version in place",
        SetupStep.AddToPath => "Add ag1s to your PATH",
        SetupStep.RegisterApp => "List AG1 Sharp in Settings, Apps",
        _ => "Add AG1 Sharp to the Start menu",
    };

    private StepRow Row(SetupStep step) => Steps[Array.IndexOf(Order, step)];

    private void OnBegan(SetupStep step, bool cancellable)
    {
        _current = step;
        _staged |= step == SetupStep.CopyFiles;
        StepRow row = Row(step);
        row.State = StepState.Running;
        row.Detail = step switch
        {
            SetupStep.VerifyPayload => string.Create(CultureInfo.InvariantCulture, $"Checking {Facts.Files} files against the release's manifest"),
            SetupStep.CopyFiles => string.Create(CultureInfo.InvariantCulture, $"0 of {Facts.Files} files"),
            SetupStep.CreateShortcut => "Asking AG1 to make its shortcut",
            _ => string.Empty,
        };
        if (!cancellable && CanCancel)
        {
            CanCancel = false;
            if (Cancelling)
            {
                Note = "The cancel came as the new version went in place; it will finish rather than leave AG1 Sharp half installed.";
            }
        }
    }

    private void OnCopied(int done, int total)
    {
        _copied = done;
        Row(SetupStep.CopyFiles).Detail = string.Create(CultureInfo.InvariantCulture, $"{done} of {total} files");
        CopiedShare = total == 0 ? 0 : (double)done / total;
    }

    /// <summary>The share of the release copied so far, from the real count of files: what the copy's line is drawn from.</summary>
    public double CopiedShare
    {
        get;
        private set => Set(ref field, value);
    }

    private void OnEnded(SetupStep step, bool changed)
    {
        StepRow row = Row(step);
        row.State = changed || step is SetupStep.CheckWindows or SetupStep.VerifyPayload or SetupStep.CopyFiles or SetupStep.AllowContained ? StepState.Done : StepState.Unchanged;
        row.Detail = step switch
        {
            SetupStep.CheckWindows => string.Create(CultureInfo.InvariantCulture, $"Windows build {Facts.OsBuild}"),
            SetupStep.VerifyPayload => string.Create(CultureInfo.InvariantCulture, $"{Facts.Files} files match"),
            SetupStep.CopyFiles => string.Create(CultureInfo.InvariantCulture, $"{_copied} files copied and checked"),
            SetupStep.PlaceFiles when Facts.Existing => "The earlier version was replaced",
            SetupStep.AddToPath when !changed => "Already on your PATH",
            SetupStep.CreateShortcut when !changed => "Not needed: this release has no desktop",
            _ => string.Empty,
        };
        if (step == SetupStep.AddToPath)
        {
            PathAdded = changed;
        }

        _placed |= step == SetupStep.PlaceFiles;
        _current = null;
    }

    private void Finish(SetupPage page)
    {
        if (page == SetupPage.Cancelled && _current is { } stopped)
        {
            StepRow row = Row(stopped);
            bool removed = _staged && !_placed;
            row.State = removed ? StepState.Removed : StepState.Skipped;
            row.Detail = removed ? "The new files were removed" : string.Empty;
        }

        foreach (StepRow row in Steps.Where(static row => row.State == StepState.Waiting))
        {
            row.State = StepState.Skipped;
        }

        if (page == SetupPage.Done && (Cancelling || Note.Length > 0))
        {
            Note = "The cancel came after the new version went in place, so it finished.";
        }
        else if (page == SetupPage.Cancelled)
        {
            Note = string.Empty;
            Advice = "Run setup again whenever you like.";
        }

        (Cancelling, CanCancel, Page) = (false, true, page);
        Changes = ChangesMade();
        Raise(nameof(CanInstall));
        Raise(nameof(Heading));
        Raise(nameof(CopyRemoved));
    }

    private void Fail(string reason)
    {
        SetupStep failed = _current ?? SetupStep.CheckWindows;
        StepRow row = Row(failed);
        row.State = StepState.Failed;
        if (_staged && !_placed)
        {
            row.Detail = "Stopped; the new files were removed";
        }

        foreach (StepRow waiting in Steps.Where(static row => row.State == StepState.Waiting))
        {
            waiting.State = StepState.Skipped;
        }

        FailedStep = failed;
        Reason = reason.Trim();
        Advice = SetupAdvice.For(failed, Facts, Reason);
        (Note, Cancelling, CanCancel, Page) = (string.Empty, false, true, SetupPage.Failed);
        Changes = ChangesMade();
        Raise(nameof(CanInstall));
        Raise(nameof(Heading));
        Raise(nameof(CopyRemoved));
    }

    /// <summary>What the install changed on the machine, from the steps that did, one sentence each.</summary>
    private List<string> ChangesMade()
    {
        string folder = Facts.Layout.InstallDirectory;
        var changes = new List<string>();

        // The program first, then the access entry it carries, then what was added for it.
        foreach (StepRow row in Steps.OrderBy(static row => row.Step == SetupStep.AllowContained ? ((int)SetupStep.PlaceFiles * 2) + 1 : (int)row.Step * 2))
        {
            string? change = (row.Step, row.State) switch
            {
                (SetupStep.PlaceFiles, StepState.Done) => Facts.Existing
                    ? string.Create(CultureInfo.InvariantCulture, $"Replaced the program in its folder, {Path.GetFileName(folder)}, with this version ({_copied} files)")
                    : string.Create(CultureInfo.InvariantCulture, $"Put the program in its folder, {Path.GetFileName(folder)} ({_copied} files)"),
                (SetupStep.AllowContained, StepState.Done) when _placed => "Let contained tools read the program's contained folder",
                (SetupStep.AddToPath, StepState.Done) => "Added the program's folder to your PATH",
                (SetupStep.RegisterApp, StepState.Done) => "Listed AG1 Sharp in Settings, Apps",
                (SetupStep.CreateShortcut, StepState.Done) => "Added AG1 Sharp to the Start menu",
                _ => null,
            };
            if (change is not null)
            {
                changes.Add(change);
            }
        }

        return changes;
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        Raise(name);
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>What the install reports, handed to the window's thread.</summary>
    private sealed class Sink(SetupWindowModel model) : ISetupProgress
    {
        public void Began(SetupStep step, bool cancellable) => model._post(() => model.OnBegan(step, cancellable));

        public void Copied(int done, int total) => model._post(() => model.OnCopied(done, total));

        public void Ended(SetupStep step, bool changed) => model._post(() => model.OnEnded(step, changed));
    }
}
