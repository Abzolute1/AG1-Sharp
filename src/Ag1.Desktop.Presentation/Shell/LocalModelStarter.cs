namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// When and how the desktop starts the local model server (plan revisions 139 and 140, on the owner's instruction of 2026-12-01
/// that choosing the local model starts it): nothing when the server answers; otherwise its settings are read, the server is
/// started once, and the starter waits, up to <see cref="LoadLimit"/>, for the Host to read the model it serves. How a process is
/// started is the desktop's (<c>LocalModelServer</c>); what to start is the person's own <see cref="FileName"/>. A backend's own
/// command (<see cref="LocalLaunchPlan.OwnCommand"/>, Strata's launcher, say) may exit with code 0 once its server answers: that is not a
/// failure while it loads, and once it has exited a server that no longer answers is started again by it, not waited for.
/// </summary>
public sealed class LocalModelStarter
{
    /// <summary>The settings file, in the desktop's folder of the data directory.</summary>
    public const string FileName = "local-server.txt";

    /// <summary>The server's output, beside its settings.</summary>
    public const string LogName = "local-server.log";

    /// <summary>How long a started server may take to load before the starter gives up.</summary>
    public static readonly TimeSpan LoadLimit = TimeSpan.FromMinutes(5);

    private readonly Func<string, string, string, string?> _start;
    private readonly Func<string?> _stopped;
    private readonly Func<bool>? _alive;
    private readonly Func<uint?>? _exitCode;
    private bool _started;
    private bool _launcherEnded;
    private LocalLaunchPlan? _plan;

    /// <summary>A starter that starts a server with <paramref name="start"/> and asks <paramref name="stopped"/> whether it ended.</summary>
    /// <param name="start">Starts the executable with its arguments, its output beside the settings; null once started, else why not.</param>
    /// <param name="stopped">Why the started server is no longer running; null while it runs.</param>
    /// <param name="alive">Whether the server it started still runs, asked without consuming its end; null when unknown.</param>
    /// <param name="exitCode">The exit code of the process <paramref name="stopped"/> last said ended; null when unknown.</param>
    public LocalModelStarter(Func<string, string, string, string?> start, Func<string?> stopped, Func<bool>? alive = null, Func<uint?>? exitCode = null) =>
        (_start, _stopped, _alive, _exitCode) = (start, stopped, alive, exitCode);

    /// <summary>
    /// The plan of the server this starter started from the settings of Models → Local models, while it still runs (D-P8-97): which
    /// model it serves, so a page can say so when another is chosen. Null when it started none from a plan, it ended, or it cannot tell.
    /// </summary>
    public LocalLaunchPlan? Running => _started && _plan is { } plan && _alive?.Invoke() == true ? plan : null;

    /// <summary>
    /// Where the plan to start the server from the settings of Models → Local models comes from (<see cref="Pages.LocalLaunchPlans"/>,
    /// on the window's connection). A null plan, or none given, falls back to <see cref="FileName"/>. A server that already answers is
    /// never started: it is attached to, as before.
    /// </summary>
    public Func<CancellationToken, Task<LocalLaunchPlan?>>? Planned { get; init; }

    /// <summary>Told each time the server answers after a wait or a start: its processes are then written down (<see cref="LocalServerOwner.Note"/>).</summary>
    public Action? Answered { get; init; }

    /// <summary>Whether the last look found a server already answering, so that nothing was started: one AG1 started, or one from outside.</summary>
    public bool Found { get; private set; }

    /// <summary>Forgets the server it started, once it was stopped: the next attempt starts one again.</summary>
    public void Forget() => (_started, _plan, _launcherEnded, Found) = (false, null, false, false);

    /// <summary>The settings in <paramref name="desktopDirectory"/>: the executable and its arguments, or nulls when unset.</summary>
    public static (string? Executable, string? Arguments) Read(string desktopDirectory)
    {
        string file = Path.Combine(desktopDirectory, FileName);
        if (!File.Exists(file))
        {
            return (null, null);
        }

        string? executable = null;
        string? arguments = null;
        foreach (string line in File.ReadAllLines(file))
        {
            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            string key = line[..equals].Trim();
            string value = line[(equals + 1)..].Trim();
            if (string.Equals(key, "executable", StringComparison.OrdinalIgnoreCase))
            {
                executable = value.Trim('"');
            }
            else if (string.Equals(key, "arguments", StringComparison.OrdinalIgnoreCase))
            {
                arguments = value;
            }
        }

        return (executable, arguments);
    }

    /// <summary>
    /// Makes sure the local server answers, as <paramref name="answers"/> tells: nothing when it does already; otherwise starts it
    /// once from the settings and waits for it to load. Null once it answers; otherwise why not, in words.
    /// </summary>
    public async Task<string?> EnsureAsync(string desktopDirectory, Func<CancellationToken, Task<bool>> answers, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(time);
        Found = await answers(cancellationToken).ConfigureAwait(true);
        if (Found)
        {
            return null;
        }

        // A backend's own command that has exited (its launcher's work done) holds no server to wait for: it is started again.
        if (_started && _plan is { OwnCommand: true } && (_launcherEnded || _stopped() is not null))
        {
            _started = false;
        }

        if (!_started && Planned is { } planned && await planned(cancellationToken).ConfigureAwait(true) is { } plan)
        {
            // The settings of Models → Local models (the owner's decision of 2026-12-03): the backend's server with the Host's arguments,
            // or a backend's own command with exactly its own.
            if (plan.Executable is null)
            {
                return plan.Why ?? "Its settings name no server program. Check the backend in Settings, Models, Backends.";
            }

            if (!File.Exists(plan.Executable))
            {
                return "The server program " + plan.Executable + " was not found. Check the backend in Settings, Models, Backends.";
            }

            if (_start(plan.Executable, plan.Arguments, desktopDirectory) is { } refused)
            {
                return refused;
            }

            (_started, _plan, _launcherEnded) = (true, plan, false);
        }

        if (!_started && StartFromFile(desktopDirectory) is { } unset)
        {
            return unset;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2), time);
        DateTimeOffset until = time.GetUtcNow() + LoadLimit;
        while (time.GetUtcNow() < until && await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(true))
        {
            if (await answers(cancellationToken).ConfigureAwait(true))
            {
                Answered?.Invoke();
                return null;
            }

            // A server that ended while loading is said at once, with why, not after the five minutes (plan revision 142); the
            // next attempt starts it again.
            if (_stopped() is { } why)
            {
                // A backend's own command may exit with code 0 once it has started its server: the wait goes on for the server.
                if (_plan is { OwnCommand: true } && _exitCode?.Invoke() == 0)
                {
                    _launcherEnded = true;
                    continue;
                }

                _started = false;
                return "The server stopped while loading, " + why;
            }
        }

        return "The server was started but did not answer within 5 minutes. Its log may say why.";
    }

    /// <summary>Starts the server from the older <see cref="FileName"/>; null once started, else why not.</summary>
    private string? StartFromFile(string desktopDirectory)
    {
        string settings = Path.Combine(desktopDirectory, FileName);
        (string? executable, string? arguments) = Read(desktopDirectory);
        if (!File.Exists(settings))
        {
            return "No model on this PC is set up yet. Add one in Settings, Models, Local models.";
        }

        if (executable is null)
        {
            return $"{settings} names no server program. Add the model in Settings, Models, Local models instead.";
        }

        if (!File.Exists(executable))
        {
            return $"The server program {executable} named in {settings} was not found.";
        }

        if (_start(executable, arguments ?? string.Empty, desktopDirectory) is { } refused)
        {
            return refused;
        }

        (_started, _plan, _launcherEnded) = (true, null, false);
        return null;
    }
}
