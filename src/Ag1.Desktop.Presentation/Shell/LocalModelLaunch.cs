using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// What the composer says while the model on this PC is started for a message (2026-12-03, the owner's "open the app, type, get an
/// answer"): nothing for a model that is not local or whose server answers; otherwise a calm "Starting Qwen 3.6 35B-A3B…" with what is
/// happening, the message held until the server answers, and, when it cannot start, exactly why in plain words with the server's own
/// last lines and its log one click away. Never a dead end: the next message, or choosing the model again, tries again.
/// </summary>
public sealed partial class LocalModelLaunch : ObservableObject
{
    /// <summary>What the composer says under the chip while the model loads.</summary>
    public const string LoadingDetail = "Loading the model into memory can take a minute. Your message is sent as soon as it is ready.";

    private readonly LocalModelStarter _starter;
    private readonly TimeProvider _time;
    private Task<bool>? _running;
    private Action? _cancel;

    /// <summary>Withdraws pending sends sharing this startup wait. A server already launched is left running.</summary>
    public void CancelWait() => _cancel?.Invoke();

    /// <summary>A launch that starts the server with <paramref name="starter"/>, waiting by <paramref name="time"/>.</summary>
    public LocalModelLaunch(LocalModelStarter starter, TimeProvider time) => (_starter, _time) = (starter, time);

    /// <summary>What the model chip says while the server starts, such as "Starting Qwen 3.6 35B-A3B…"; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStarting))]
    public partial string? Status { get; private set; }

    /// <summary>What is happening while it starts, in one line; null otherwise.</summary>
    [ObservableProperty]
    public partial string? Detail { get; private set; }

    /// <summary>Why the model did not start, in plain words with the server's own last lines; null when nothing went wrong.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    /// <summary>The server's log, for "Open its log", when it was started and did not answer; null otherwise.</summary>
    [ObservableProperty]
    public partial string? LogPath { get; private set; }

    /// <summary>Whether the server is being started now.</summary>
    public bool IsStarting => Status is not null;

    /// <summary>
    /// Makes sure <paramref name="model"/> can answer before a message goes to it: true at once for a model that does not run on this PC,
    /// or whose server answers (<paramref name="answers"/>); otherwise the server is started from the model's saved settings and waited
    /// for, true once it answers and false when it could not start, with <see cref="Problem"/> saying why. One start at a time: a second
    /// caller waits for the first.
    /// </summary>
    public Task<bool> EnsureAsync(ModelChoice? model, string desktopDirectory, Func<CancellationToken, Task<bool>> answers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answers);
        if (model is not { ManagedLocal: true })
        {
            Problem = null;
            LogPath = null;
            return Task.FromResult(true);
        }

        if (_running is { IsCompleted: false } running)
        {
            return cancellationToken.CanBeCanceled ? running.WaitAsync(cancellationToken) : running;
        }

        _running = WaitForServerAsync(model.Name, desktopDirectory, answers, cancellationToken);
        return _running;
    }

    private async Task<bool> WaitForServerAsync(string name, string desktopDirectory, Func<CancellationToken, Task<bool>> answers, CancellationToken cancellationToken)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _cancel = wait.Cancel;
        try
        {
            bool ready = await RunAsync(name, desktopDirectory, answers, wait.Token).ConfigureAwait(true);
            wait.Token.ThrowIfCancellationRequested();
            return ready;
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            Problem = "Stopped waiting. No message was sent. The server may still be loading.";
            LogPath = null;
            return false;
        }
        finally
        {
            _cancel = null;
        }
    }

    private async Task<bool> RunAsync(string name, string desktopDirectory, Func<CancellationToken, Task<bool>> answers, CancellationToken cancellationToken)
    {
        if (await answers(cancellationToken).ConfigureAwait(true))
        {
            (Problem, LogPath) = (null, null);
            return true;
        }

        (Status, Detail, Problem, LogPath) = ("Starting " + name + "…", LoadingDetail, null, null);
        string? why;
        try
        {
            why = await _starter.EnsureAsync(desktopDirectory, answers, _time, cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            (Status, Detail) = (null, null);
        }

        if (why is null)
        {
            return true;
        }

        string log = Path.Combine(desktopDirectory, LocalModelStarter.LogName);
        Problem = name + " did not start. " + why + " Your message is kept: send it again to try once more.";
        LogPath = File.Exists(log) ? log : null;
        return false;
    }
}
