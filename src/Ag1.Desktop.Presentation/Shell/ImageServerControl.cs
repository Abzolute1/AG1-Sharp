using System.ComponentModel;
using Ag1.Desktop.Presentation.Design;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The local image server in Settings. Only the owner's click can start it. A start is cancellable, even if verification
/// completes late. The user's WebUI port is kept separately. Neither a failure nor a late exit switches a photo to another server.
/// </summary>
public sealed class ImageServerControl(Func<CancellationToken, Task<IImageServerProcess>> launch) : IDisposable
{
    private Action? _cancelStart;
    private IImageServerProcess? _running;
    private string? _problem;
    private bool _disposed;

    /// <summary>Raised on the caller's UI thread, including when a launch finishes after leaving Settings.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the owner has chosen this engine for this window.</summary>
    public bool Active => _cancelStart is not null || _running is not null || _problem is not null;

    /// <summary>Zero blocks sending while this server is unavailable. Null means the user's own configured port.</summary>
    public int? RequestPort => !Active ? null : _running is { Listening: true } ready ? ready.Port : 0;

    /// <summary>The label of the current action.</summary>
    public string Action => _cancelStart is not null ? "Cancel" : _running is { Listening: true } ? "Stop" : Active ? "Dismiss" : "Start";

    /// <summary>Status for the settings row, including how to use the model or recover.</summary>
    public string Description => _problem ?? (_cancelStart is not null
        ? "Checking the installed files and starting the model on this PC…"
        : _running is { Listening: true }
            ? "Running on this PC. Choose Local image in chat. Stopping Qwen cancels the current image and frees memory."
            : _running is not null
                ? "Qwen Image stopped. Dismiss this message to use your server or start Qwen again."
                : "Runs on the CPU. Allow several minutes per image. Stops when you close AG1.");

    /// <summary>Apply the live destination only to the current message.</summary>
    public ImagePreferences ForSend(ImagePreferences saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        return RequestPort is { } port ? saved with { Port = port } : saved;
    }

    /// <summary>Start, cancel, stop or dismiss a failed launch.</summary>
    public async Task ToggleAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Active)
        {
            Stop();
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        using var start = new CancellationTokenSource();
        Action cancel = start.Cancel;
        _cancelStart = cancel;
        Changed?.Invoke(this, EventArgs.Empty);
        IImageServerProcess? pending = null;
        try
        {
            pending = await launch(start.Token).ConfigureAwait(true);
            start.Token.ThrowIfCancellationRequested();
            if (pending.Port is < 1024 or > 65535 || !pending.Listening)
            {
                throw new IOException("The image server did not open its own port.");
            }

            _running = pending;
            pending = null;
        }
        catch (OperationCanceledException) when (start.IsCancellationRequested)
        {
            // The owner cancelled or closed the window.
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or ArgumentException)
        {
            if (ReferenceEquals(_cancelStart, cancel))
            {
                _problem = error is InvalidDataException
                    ? "AG1 couldn’t verify the Qwen Image files. Check the installation before trying again."
                    : "Qwen Image couldn’t start. Check the installation and available memory, then try again.";
            }
        }
        finally
        {
            pending?.Dispose();
            if (ReferenceEquals(_cancelStart, cancel))
            {
                _cancelStart = null;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void Stop()
    {
        Action? cancel = _cancelStart;
        _cancelStart = null;
        cancel?.Invoke();
        _running?.Dispose();
        _running = null;
        _problem = null;
    }

    /// <summary>Release only what this window started. Never adopt a server found on an existing port.</summary>
    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
