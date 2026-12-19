#if DEBUG
namespace Ag1.Desktop.Views;

/// <summary>
/// A debug build's hand on the composer's paste for the long-paste UI tests (row D-P8-120): honoured only in an unseen window
/// (<see cref="UnseenWindow"/>) with <c>AG1S_DESKTOP_PASTE_PROBE=1</c>, so that no test reads or writes the clipboard of the owner's
/// session. A test writes <c>paste-probe/&lt;name&gt;.paste</c> (a Ctrl+V of its text) or <c>&lt;name&gt;.plain</c> (a Ctrl+Shift+V)
/// into the data directory; the probe gives the text to <see cref="ComposerView.PasteText"/>, the one place a paste of words is decided.
/// <c>&lt;name&gt;.inline</c> puts the first long paste on the message into it as text, as its menu does.
/// </summary>
internal sealed class PasteProbe
{
    /// <summary>The variable a test sets, to <c>1</c>.</summary>
    public const string Variable = "AG1S_DESKTOP_PASTE_PROBE";

    /// <summary>The probes started, held so that neither they nor their timers are collected.</summary>
    private static readonly List<PasteProbe> Kept = [];

    private readonly ComposerView _composer;
    private readonly string _folder;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _timer;

    private PasteProbe(ComposerView composer, string folder)
    {
        _composer = composer;
        _folder = folder;
    }

    /// <summary>Starts the probe when the test asked for it in an unseen window.</summary>
    public static void Start(ComposerView composer, string dataDirectory)
    {
        if (!Requested)
        {
            return;
        }

        var probe = new PasteProbe(composer, Path.Combine(dataDirectory, "paste-probe"));
        Directory.CreateDirectory(probe._folder);
        probe._timer = composer.DispatcherQueue.CreateTimer();
        probe._timer.Interval = TimeSpan.FromMilliseconds(50);
        probe._timer.Tick += (_, _) => probe.Poll();
        probe._timer.Start();
        Kept.Add(probe);
    }

    private static bool Requested => string.Equals(Environment.GetEnvironmentVariable(Variable), "1", StringComparison.Ordinal)
        && UnseenWindow.Requested(Environment.GetEnvironmentVariable(Ag1.Contracts.Ipc.HostEnvironment.DataDirectoryVariable),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    // Only fixed files under this unseen test window's own temporary profile can stand in for a desktop drop or paste.
    public static async Task FirstPictureAsync(Func<Windows.ApplicationModel.DataTransfer.DataPackageView?, Task> receive)
    {
        if (!Requested)
        {
            return;
        }

        string folder = SingleInstance.DataDirectory();
        string path = Path.Combine(folder, "test-photo.png");
        if (!File.Exists(path))
        {
            return;
        }

        var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        if (File.Exists(Path.Combine(folder, "test-bitmap")))
        {
            package.SetBitmap(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromFile(file));
        }
        else
        {
            package.SetStorageItems([file]);
        }

        await receive(package.GetView()).ConfigureAwait(true);
    }

    private void Poll()
    {
        string? call = Directory.EnumerateFiles(_folder).Where(static path => !path.EndsWith(".part", StringComparison.Ordinal)).Order(StringComparer.Ordinal).FirstOrDefault();
        if (call is null)
        {
            return;
        }

        string text = File.ReadAllText(call);
        File.Delete(call);
        switch (Path.GetExtension(call))
        {
            case ".paste":
                _composer.PasteText(text, plain: false);
                break;
            case ".plain":
                _composer.PasteText(text, plain: true);
                break;
            case ".inline" when _composer.Context?.Shell.Conversation?.Attachments.PastedItems is [{ } first, ..]:
                _composer.PutInline(first);
                break;
            default:
                break;
        }
    }
}
#endif
