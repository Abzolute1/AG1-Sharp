using System.Collections.ObjectModel;
using System.Globalization;
using Ag1.Contracts.Model;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The files attached to the message being written (2026-12-03), sent with it on <c>prompt.send</c> as its <c>Attachments</c>: each a
/// file inside the session's folder, named by its path there, or for a chat with no folder a file anywhere on this PC, named by its full
/// path, which the Host copies into the chat's folder. The Host's limits are said here plainly before anything is sent: at most
/// <see cref="MostFiles"/> files, text files and images (images of 2026-12-04) only, and for a chat at most 1 MB a text file; a text file
/// outside a session's folder is refused in words. The Host checks each again and refuses in its own words what it does not take.
/// </summary>
public sealed partial class Attachments : ObservableObject
{
    /// <summary>The most files one message takes, as the Host takes them.</summary>
    public const int MostFiles = 8;

    /// <summary>The most bytes of a file a chat with no folder takes.</summary>
    public const long MostChatBytes = 1L << 20;

    /// <summary>The files attached, in the order they were added.</summary>
    public ObservableCollection<AttachedFile> Items { get; } = [];

    /// <summary>Why a file was not attached, in plain words; empty when every file was.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    public partial string Problem { get; private set; } = string.Empty;

    /// <summary>Whether the row above the input shows: a file is attached, or one was refused.</summary>
    public bool IsShown => Items.Count > 0 || Problem.Length > 0;

    /// <summary>
    /// Attaches the files of <paramref name="files"/> (each its full path, its size and whether it is text) to a message of a session
    /// whose folder is <paramref name="folder"/>, or of a chat with no folder when <paramref name="chat"/>. A file already attached is not
    /// attached twice; the first file refused says why.
    /// </summary>
    public void Add(IEnumerable<(string Path, long Bytes, bool IsText)> files, string folder, bool chat)
    {
        ArgumentNullException.ThrowIfNull(files);
        Add(files.Select(static file => (file.Path, file.Bytes, file.IsText, false)), folder, chat);
    }

    /// <summary>
    /// Attaches the files of <paramref name="files"/>, each also saying whether it is an image (images of 2026-12-04). An image is taken
    /// from anywhere on this PC, since the Host keeps it apart from the folder, up to <see cref="ImageLimits.MaxSourceBytes"/> and
    /// <see cref="ImageLimits.MaxPerMessage"/> to a message; a model that cannot see is said at once (<see cref="Blind"/>).
    /// </summary>
    public void Add(IEnumerable<(string Path, long Bytes, bool IsText, bool IsImage)> files, string folder, bool chat)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(folder);
        string? problem = null;
        int left = 0, imagesLeft = 0;
        foreach ((string path, long bytes, bool isText, bool isImage) in files)
        {
            string name = Path.GetFileName(path);
            if (Items.Any(item => string.Equals(item.FullPath, path, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (Items.Count(static item => !item.IsPasted) >= MostFiles || (isImage && Items.Count(static item => item.IsImage) >= ImageLimits.MaxPerMessage))
            {
                left += isImage ? 0 : 1;
                imagesLeft += isImage ? 1 : 0;
                continue;
            }

            string? inside = chat ? path : Inside(path, folder);
            string? refused = isImage ? (bytes > ImageLimits.MaxSourceBytes ? ImageWords.TooLarge(name) : null)
                : !isText ? name + " is neither a text file nor a " + ImageWords.Kinds + " image, so it cannot be attached."
                : inside is null ? name + " is outside this session's folder. Attach files from inside the folder, or copy the file there first."
                : chat && bytes > MostChatBytes ? name + " is larger than 1 MB, the most a chat takes as an attached file."
                : null;
            if (refused is not null)
            {
                problem ??= refused;
                continue;
            }

            Items.Add(new AttachedFile(name, path, inside ?? path) { IsImage = isImage });
        }

        if (imagesLeft > 0)
        {
            problem ??= ImageWords.LeftOut(imagesLeft);
        }

        if (left > 0)
        {
            problem ??= string.Create(CultureInfo.CurrentCulture, $"A message takes at most {MostFiles} files, so {(left == 1 ? "1 was" : left + " were")} left out.");
        }

        Problem = problem ?? BlindProblem ?? string.Empty;
        OnPropertyChanged(nameof(IsShown));
    }

    /// <summary>
    /// The name of the model chosen now when the Host says it cannot see images; null when it can or is not known (images of 2026-12-04).
    /// While it is set and an image is attached, the composer says so in one sentence and the message waits.
    /// </summary>
    public string? Blind
    {
        get;
        set
        {
            field = value;
            Problem = BlindProblem ?? (Problem.Length > 0 && Problem.Contains("cannot see images", StringComparison.Ordinal) ? string.Empty : Problem);
            OnPropertyChanged(nameof(IsShown));
        }
    }

    /// <summary>Whether the message may leave as it is: no image waits for a model that cannot see it.</summary>
    public bool CanSend => BlindProblem is null;

    /// <summary>The sentence of a model that cannot see the images attached; null when none waits.</summary>
    public string? BlindProblem => Blind is { } model && Items.Any(static item => item.IsImage) ? ImageWords.CannotSee(model) : null;

    /// <summary>
    /// The file the owner points at on the mockup board, attached for that alone (plan revision 184, row D-P8-107); null when none is. A
    /// file the owner attached by hand is never it.
    /// </summary>
    public AttachedFile? Picked { get; private set; }

    /// <summary>
    /// Names the file the owner pointed at on the mockup board in the message, in the place of the one pointed at before, or takes that one
    /// off when <paramref name="file"/> is null. Pointing at the same file again changes nothing; a file already attached stays as it was.
    /// </summary>
    public void Pick((string Path, long Bytes, bool IsText, bool IsImage)? file, string folder, bool chat)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (file is { } same && Picked is { } kept && string.Equals(kept.FullPath, same.Path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        int at = Picked is { } before ? Items.IndexOf(before) : -1;
        if (at >= 0)
        {
            Items.RemoveAt(at);
        }

        Picked = null;
        if (file is { } next && !Items.Any(item => string.Equals(item.FullPath, next.Path, StringComparison.OrdinalIgnoreCase)))
        {
            int count = Items.Count;
            Add([next], folder, chat);
            if (Items.Count > count)
            {
                Picked = Items[^1];

                // In the place of the one it follows, so that the row does not move.
                if (at >= 0 && at < Items.Count - 1)
                {
                    Items.Move(Items.Count - 1, at);
                }
            }

            return;
        }

        Problem = BlindProblem ?? string.Empty;
        OnPropertyChanged(nameof(IsShown));
    }

    /// <summary>The mockup of the session's board the message is about (2026-12-10); null when it is about none.</summary>
    public AttachedFile? Referred { get; private set; }

    /// <summary>
    /// Makes the message about <paramref name="reference"/>, a version of a mockup of the session's board, in the place of the one before;
    /// about none for null. The same mockup and version again changes nothing.
    /// </summary>
    public void Refer(Preview.MockupReference? reference)
    {
        if (reference is not null && Referred?.Mockup == reference)
        {
            return;
        }

        int at = Referred is { } before ? Items.IndexOf(before) : -1;
        if (at >= 0)
        {
            Items.RemoveAt(at);
        }

        Referred = null;
        if (reference is not null)
        {
            // Its tooltip is the mockup's title; it has no path and is never sent as a file.
            Referred = new AttachedFile(Preview.MockupWords.Row(reference), reference.Title, string.Empty) { Mockup = reference };
            Items.Insert(at >= 0 ? at : 0, Referred);
        }

        OnPropertyChanged(nameof(IsShown));
    }

    /// <summary>Takes <paramref name="file"/> off the message.</summary>
    public void Remove(AttachedFile file)
    {
        Picked = ReferenceEquals(file, Picked) ? null : Picked;
        Referred = ReferenceEquals(file, Referred) ? null : Referred;
        _ = Items.Remove(file);
        Problem = BlindProblem ?? string.Empty;
        OnPropertyChanged(nameof(IsShown));
    }

    /// <summary>Says why the files cannot go with this message; they stay attached.</summary>
    public void Refuse(string problem)
    {
        Problem = problem ?? string.Empty;
    }

    /// <summary>Whether a file or an image is attached; a long paste is not a file (row D-P8-120), so a plan or a goal takes it.</summary>
    public bool HasFiles => Items.Any(static item => !item.IsPasted && !item.IsMockup);

    /// <summary>The long pastes on the message, in the order they were pasted (row D-P8-120).</summary>
    public IReadOnlyList<AttachedFile> PastedItems => [.. Items.Where(static item => item.IsPasted)];

    /// <summary>
    /// The words a message with <paramref name="typed"/> typed is sent with (row D-P8-120): the typed words, then each long paste after a
    /// blank line; the text of a plain message and the objective of a plan or a goal alike. A message about a mockup of the session's
    /// board begins with its name and version, on a line of their own (2026-12-10).
    /// </summary>
    public string MessageWith(string typed) => Preview.MockupWords.Message(Referred?.Mockup, PastedText.Message(typed, PastedItems.Select(static item => item.Pasted!)));

    /// <summary>
    /// Puts a long paste on the message as a document (row D-P8-120): <paramref name="text"/> as kept at <paramref name="path"/>, named
    /// "Pasted text", then "Pasted text 2" and on, by the first number no paste on the message has.
    /// </summary>
    public AttachedFile Paste(string text, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);
        int number = 1;
        while (Items.Any(item => item.IsPasted && string.Equals(item.Name, PastedText.Named(number), StringComparison.Ordinal)))
        {
            number++;
        }

        var pasted = new AttachedFile(PastedText.Named(number), path, path) { Pasted = text };
        Items.Add(pasted);
        OnPropertyChanged(nameof(IsShown));
        return pasted;
    }

    /// <summary>Restore a failed send ahead of newer items. Keep a newer board selection if one was made.</summary>
    public void Restore(IReadOnlyList<AttachedFile> pasted, AttachedFile? picked = null)
    {
        ArgumentNullException.ThrowIfNull(pasted);
        for (int at = pasted.Count - 1; at >= 0; at--)
        {
            AttachedFile file = pasted[at];
            if (file.IsMockup)
            {
                if (Referred is not null)
                {
                    continue;
                }

                Referred = file;
            }
            else if (ReferenceEquals(file, picked) && Picked is not null)
            {
                continue;
            }

            if (!Items.Contains(file))
            {
                if (ReferenceEquals(file, picked))
                {
                    Picked = file;
                }

                Items.Insert(0, file);
            }
        }

        Problem = BlindProblem ?? Problem;
        OnPropertyChanged(nameof(IsShown));
    }

    /// <summary>
    /// The files as <c>prompt.send</c> names them, taken off the row with the long pastes as the message leaves; null when no file is
    /// attached. The pastes travel in the message's words (<see cref="PastedText.Message"/>), read before this.
    /// </summary>
    public IReadOnlyList<string>? Take()
    {
        IReadOnlyList<string>? sent = HasFiles ? [.. Items.Where(static item => !item.IsPasted && !item.IsMockup).Select(static item => item.Sent)] : null;
        Items.Clear();
        Picked = null;
        Referred = null;
        Problem = string.Empty;
        OnPropertyChanged(nameof(IsShown));
        return sent;
    }

    /// <summary><paramref name="path"/> relative to <paramref name="folder"/>, with forward slashes; null when it is not inside it.</summary>
    private static string? Inside(string path, string folder)
    {
        if (folder.Length == 0)
        {
            return null;
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string full = Path.GetFullPath(path);
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? full[(root.Length + 1)..].Replace('\\', '/')
            : null;
    }
}
