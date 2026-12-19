namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// One window's unsent messages. A session can outlive its view or be reopened on a new Host
/// connection. Keep its words and attachments together in memory, without writing another copy.
/// </summary>
public sealed class ComposerDrafts
{
    private readonly Dictionary<string, string> _words = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Attachments> _files = new(StringComparer.Ordinal);
    private string? _active;

    public Attachments FilesFor(string sessionId)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        if (!_files.TryGetValue(sessionId, out Attachments? files))
        {
            files = new Attachments();
            _files.Add(sessionId, files);
        }

        return files;
    }

    /// <summary>Save the outgoing box and take the incoming draft out of storage.</summary>
    public string SwitchTo(string? sessionId, string current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (string.Equals(_active, sessionId, StringComparison.Ordinal))
        {
            return current;
        }

        if (_active is not null && current.Length > 0)
        {
            _words[_active] = current;
        }

        _active = sessionId;
        return sessionId is not null && _words.Remove(sessionId, out string? restored) ? restored : string.Empty;
    }

    /// <summary>The folder chooser must never replace another conversation's unsent work.</summary>
    public bool HasStoredDraft(string sessionId) => _words.ContainsKey(sessionId) || _files.GetValueOrDefault(sessionId)?.Items.Count > 0;

    /// <summary>
    /// Only an explicit folder change may transfer a draft. SwitchTo has already saved the text as
    /// it stood at the switch, including edits made while the folder was being granted. Do not
    /// replace text entered in the destination since then, or copy a reference to another board.
    /// </summary>
    public string? MoveToFolder(string from, string to, string current)
    {
        ArgumentException.ThrowIfNullOrEmpty(from);
        ArgumentException.ThrowIfNullOrEmpty(to);
        ArgumentNullException.ThrowIfNull(current);
        if (string.Equals(from, to, StringComparison.Ordinal) || !string.Equals(_active, to, StringComparison.Ordinal)
            || current.Length != 0 || HasStoredDraft(to))
        {
            return null;
        }

        Attachments origin = FilesFor(from);
        Attachments destination = FilesFor(to);
        foreach (AttachedFile paste in origin.PastedItems)
        {
            destination.Paste(paste.Pasted!, paste.FullPath);
            origin.Remove(paste);
        }

        return _words.Remove(from, out string? words) ? words : string.Empty;
    }

    /// <summary>Remove a file from the old draft only once the new folder has accepted its full path.</summary>
    public void ConfirmMovedFiles(string from, string to, IReadOnlyList<AttachedFile> offered)
    {
        ArgumentNullException.ThrowIfNull(offered);
        if (!string.Equals(_active, to, StringComparison.Ordinal) || string.Equals(from, to, StringComparison.Ordinal))
        {
            return;
        }

        Attachments origin = FilesFor(from);
        Attachments destination = FilesFor(to);
        foreach (AttachedFile file in offered)
        {
            if (!file.IsPasted && !file.IsMockup && origin.Items.Any(current => ReferenceEquals(current, file))
                && destination.Items.Any(added => !added.IsPasted && !added.IsMockup && string.Equals(added.FullPath, file.FullPath, StringComparison.OrdinalIgnoreCase)))
            {
                origin.Remove(file);
            }
        }
    }

    /// <summary>Restore a failed send ahead of any newer draft. Return null to leave another session's box untouched.</summary>
    public string? ReturnTo(string sessionId, string typed, string current)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(current);
        bool here = string.Equals(sessionId, _active, StringComparison.Ordinal);
        string newer = here ? current : _words.GetValueOrDefault(sessionId, string.Empty);
        string restored = typed.Length == 0 || newer.Length == 0 ? typed + newer : typed + Environment.NewLine + newer;
        if (here)
        {
            return restored;
        }

        if (restored.Length > 0)
        {
            _words[sessionId] = restored;
        }

        return null;
    }
}
