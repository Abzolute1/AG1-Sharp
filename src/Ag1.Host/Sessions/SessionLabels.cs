using System.Text.Json;
using Ag1.Domain.Ids;

namespace Ag1.Host.Sessions;

/// <summary>
/// <c>session-labels.json</c> in the data folder (desktop of 2026-12-03): the owner's own title of each session, and whether it is
/// pinned, archived or deleted. They are labels for the lists a person reads; the journal keeps every event of every session as it
/// was. The Host alone writes the file, whole and then moved into place. One it cannot read is set aside as
/// <c>session-labels.json.unreadable</c>, never overwritten, and the labels start empty.
/// </summary>
internal sealed class SessionLabels
{
    /// <summary>The longest title of a session's own, in characters.</summary>
    public const int MaxTitle = 80;

    private readonly Lock _gate = new();
    private readonly string? _path;
    private Dictionary<string, SessionLabel>? _labels;

    /// <summary>The labels kept in <paramref name="dataDirectory"/>; with none, kept in memory for the Host's life.</summary>
    public SessionLabels(string? dataDirectory) => _path = dataDirectory is null ? null : Path.Combine(dataDirectory, "session-labels.json");

    /// <summary>The labels of <paramref name="sessionId"/>; empty ones when it has none.</summary>
    public SessionLabel Of(SessionId sessionId)
    {
        lock (_gate)
        {
            return Read().TryGetValue(TypedId.Format(sessionId), out SessionLabel? label) ? label : new SessionLabel();
        }
    }

    /// <summary>Whether <paramref name="sessionId"/> was deleted.</summary>
    public bool IsDeleted(SessionId sessionId) => Of(sessionId).DeletedUtc is not null;

    /// <summary>Changes the labels of <paramref name="sessionId"/> and keeps them; returns them as they are now.</summary>
    /// <exception cref="IOException">They could not be written; nothing changed.</exception>
    public SessionLabel Change(SessionId sessionId, Func<SessionLabel, SessionLabel> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            string key = TypedId.Format(sessionId);
            var labels = new Dictionary<string, SessionLabel>(Read(), StringComparer.Ordinal);
            SessionLabel next = change(labels.TryGetValue(key, out SessionLabel? had) ? had : new SessionLabel());
            if (next.SaysNothing())
            {
                labels.Remove(key);
            }
            else
            {
                labels[key] = next;
            }

            Write(labels);
            _labels = labels;
            return next;
        }
    }

    private Dictionary<string, SessionLabel> Read()
    {
        if (_labels is not null)
        {
            return _labels;
        }

        _labels = new Dictionary<string, SessionLabel>(StringComparer.Ordinal);
        if (_path is null || !File.Exists(_path))
        {
            return _labels;
        }

        try
        {
            if (JsonSerializer.Deserialize(File.ReadAllBytes(_path), SessionLabelsJsonContext.Default.SessionLabelsFile) is { Version: 1, Sessions: { } read })
            {
                _labels = new Dictionary<string, SessionLabel>(read, StringComparer.Ordinal);
            }
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            SetAside();
        }

        return _labels;
    }

    /// <summary>Keeps a file that cannot be read beside the new one, so that no label is lost unseen.</summary>
    private void SetAside()
    {
        try
        {
            File.Move(_path!, _path + ".unreadable", overwrite: false);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            // An earlier unreadable file is kept as it was; this one stays where it is until the next write replaces it.
        }
    }

    private void Write(Dictionary<string, SessionLabel> labels)
    {
        if (_path is null)
        {
            return;
        }

        string temporary = _path + ".new";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new SessionLabelsFile(1, labels), SessionLabelsJsonContext.Default.SessionLabelsFile));
        File.Move(temporary, _path, overwrite: true);
    }
}
