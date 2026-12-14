using System.Globalization;
using System.Text;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Where the owner's long pastes are kept (row D-P8-120): each a UTF-8 text file in the folder pasted pictures are written to, named
/// "Pasted text &lt;time&gt;.txt", removed a day later as a pasted picture is, or at once when its document is taken off the message.
/// Nothing of a paste is written anywhere else. The texts kept are also what the transcript recognises in the owner's message to fold
/// them (<see cref="PastedText.Fold"/>); one removed shows there as the words it is.
/// </summary>
public sealed class PastedTexts
{
    /// <summary>How long a paste is kept, as a pasted picture is.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(1);

    private const string Stem = "Pasted text ";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Lock _gate = new();
    private readonly string _folder;
    private readonly TimeProvider _time;
    private Dictionary<string, string>? _known;

    /// <summary>Keeps pastes in <paramref name="folder"/>, timed by <paramref name="time"/>.</summary>
    public PastedTexts(string folder, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentNullException.ThrowIfNull(time);
        _folder = folder;
        _time = time;
    }

    /// <summary>The app's own store, set once the composer is attached; null before, when nothing is folded.</summary>
    public static PastedTexts? Shared { get; set; }

    /// <summary>The folder the pastes are kept in.</summary>
    public string Folder => _folder;

    /// <summary>The texts kept now, read from the folder once and then followed.</summary>
    public IReadOnlyCollection<string> Known
    {
        get
        {
            lock (_gate)
            {
                return [.. Read().Values];
            }
        }
    }

    /// <summary>Keeps <paramref name="text"/> as a new file, after removing what is older than a day; its full path.</summary>
    public string Keep(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_gate)
        {
            Directory.CreateDirectory(_folder);
            RemoveOld();
            string stem = Stem + _time.GetLocalNow().ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
            string path = Path.Combine(_folder, stem + ".txt");
            for (int again = 2; File.Exists(path); again++)
            {
                path = Path.Combine(_folder, stem + " (" + again.ToString(CultureInfo.InvariantCulture) + ").txt");
            }

            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = Utf8.GetBytes(text);
                file.Write(bytes);
            }

            Read()[path] = text;
            return path;
        }
    }

    /// <summary>Removes the paste kept at <paramref name="path"/>: its document was taken off the message.</summary>
    public void Forget(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            if (!Read().Remove(path))
            {
                return;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception busy) when (busy is IOException or UnauthorizedAccessException)
            {
                // Removed a day later with the rest.
            }
        }
    }

    /// <summary>Removes the pastes kept more than a day ago.</summary>
    public void RemoveOld()
    {
        lock (_gate)
        {
            if (!Directory.Exists(_folder))
            {
                return;
            }

            DateTime before = (_time.GetUtcNow() - Kept).UtcDateTime;
            foreach (string old in Directory.EnumerateFiles(_folder, Stem + "*.txt"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(old) < before)
                    {
                        File.Delete(old);
                        _known?.Remove(old);
                    }
                }
                catch (Exception busy) when (busy is IOException or UnauthorizedAccessException)
                {
                    // Removed next time.
                }
            }
        }
    }

    /// <summary>The texts kept, by path; read from the folder the first time.</summary>
    private Dictionary<string, string> Read()
    {
        if (_known is { } known)
        {
            return known;
        }

        known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(_folder))
        {
            DateTime before = (_time.GetUtcNow() - Kept).UtcDateTime;
            foreach (string path in Directory.EnumerateFiles(_folder, Stem + "*.txt"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(path) >= before)
                    {
                        known[path] = File.ReadAllText(path, Utf8);
                    }
                }
                catch (Exception busy) when (busy is IOException or UnauthorizedAccessException)
                {
                    // Not folded; the message shows it as words.
                }
            }
        }

        _known = known;
        return known;
    }
}
