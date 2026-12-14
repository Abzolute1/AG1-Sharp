#if DEBUG
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Preview;

/// <summary>
/// A debug build's hand on the preview's browser for the mockup board's UI tests (plan revision 177): honoured only in an unseen window
/// (<see cref="UnseenWindow"/>) with <c>AG1S_DESKTOP_BOARD_PROBE=1</c>. A test writes <c>board-probe/&lt;name&gt;.call</c> into the data
/// directory, a DevTools method on its first line and its parameters after; the probe runs it on the page and writes the answer, or
/// <c>error:</c> and why, into <c>board-probe/&lt;name&gt;.answer</c>. The owner's gestures are given as the browser's own input events
/// (<c>Input.dispatchMouseEvent</c>, <c>Input.dispatchKeyEvent</c>), which reach the page alone: no pointer moves and no key reaches the
/// desktop. A picture of the pane or of one frame is <c>Page.captureScreenshot</c>, clipped to the frame.
/// </summary>
internal sealed class BoardProbe
{
    /// <summary>The variable a test sets, to <c>1</c>.</summary>
    public const string Variable = "AG1S_DESKTOP_BOARD_PROBE";

    /// <summary>The probes started, held so that neither they nor their timers are collected.</summary>
    private static readonly List<BoardProbe> Kept = [];

    private readonly WebView2 _view;
    private readonly string _folder;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _timer;
    private bool _running;

    private BoardProbe(WebView2 view, string folder)
    {
        _view = view;
        _folder = folder;
    }

    /// <summary>Starts the probe when the test asked for it in an unseen window.</summary>
    public static void Start(WebView2 view, string dataDirectory)
    {
        bool unseen = UnseenWindow.Requested(Environment.GetEnvironmentVariable(Ag1.Contracts.Ipc.HostEnvironment.DataDirectoryVariable), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        if (!unseen || !string.Equals(Environment.GetEnvironmentVariable(Variable), "1", StringComparison.Ordinal))
        {
            return;
        }

        var probe = new BoardProbe(view, Path.Combine(dataDirectory, "board-probe"));
        Directory.CreateDirectory(probe._folder);
        probe._timer = view.DispatcherQueue.CreateTimer();
        probe._timer.Interval = TimeSpan.FromMilliseconds(30);
        probe._timer.Tick += (_, _) => probe.Poll();
        probe._timer.Start();
        Kept.Add(probe);
    }

    private void Poll()
    {
        if (_running || _view.CoreWebView2 is null)
        {
            return;
        }

        string? call = Directory.EnumerateFiles(_folder, "*.call").Order(StringComparer.Ordinal).FirstOrDefault();
        if (call is null)
        {
            return;
        }

        // A file another process (a scanner, the indexer) holds for a moment is read on a later tick.
        string[] lines;
        try
        {
            lines = File.ReadAllText(call).Split('\n', 2);
            File.Delete(call);
        }
        catch (IOException)
        {
            return;
        }

        _running = true;
        _ = RunAsync(Path.GetFileNameWithoutExtension(call), lines[0].Trim(), lines.Length > 1 && lines[1].Trim().Length > 0 ? lines[1] : "{}");
    }

    private async Task RunAsync(string name, string method, string parameters)
    {
        string answer;
        try
        {
            answer = await _view.CoreWebView2.CallDevToolsProtocolMethodAsync(method, parameters).AsTask().ConfigureAwait(true);
        }
        catch (Exception failed) when (failed is not OutOfMemoryException)
        {
            answer = "error: " + failed.Message;
        }

        try
        {
            string part = Path.Combine(_folder, name + ".answer.part");
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await File.WriteAllTextAsync(part, answer).ConfigureAwait(true);
                    File.Move(part, Path.Combine(_folder, name + ".answer"), overwrite: true);
                    break;
                }
                catch (IOException) when (attempt < 100)
                {
                    // Held for a moment by another process: tried again shortly.
                    await Task.Delay(TimeSpan.FromMilliseconds(30), TimeProvider.System).ConfigureAwait(true);
                }
            }
        }
        finally
        {
            _running = false;
        }
    }
}
#endif
