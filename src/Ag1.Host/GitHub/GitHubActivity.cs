using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;

namespace Ag1.Host.GitHub;

/// <summary>
/// The record of what models did on GitHub (2026-12-03): every request a model caused, read or write, with when, which chat, which model,
/// which repository, what it did in a few words, how it ended and the page on GitHub. The journal keeps every call in full and for good;
/// this keeps what the journal does not index (the repository, the model, the link) in <c>github-activity.jsonl</c> of the data
/// directory, bounded to <see cref="Kept"/> entries, so the owner can read it per repository and per model. Only the owner empties it.
/// </summary>
internal sealed class GitHubActivity
{
    /// <summary>The most entries kept; past <see cref="Kept"/> plus a quarter, the oldest are dropped down to <see cref="Kept"/>.</summary>
    public const int Kept = 2_000;

    private const int MaxText = 300;
    private readonly string _file;
    private readonly Lock _gate = new();
    private int? _count;

    /// <summary>The record of the data directory <paramref name="dataDirectory"/>.</summary>
    public GitHubActivity(string dataDirectory) => _file = Path.Combine(dataDirectory, "github-activity.jsonl");

    /// <summary>Told when the owner emptied the record; the Host sends <c>github.changed</c>.</summary>
    public Action<string>? Changed { get; set; }

    /// <summary>Adds one entry; a record that cannot be written loses the entry, never the request.</summary>
    public void Add(GitHubActivityEntryBody entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        GitHubActivityEntryBody bounded = entry with { What = Cut(entry.What), Result = Cut(entry.Result), Link = entry.Link is { Length: <= 2048 } link ? link : null };
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.AppendAllText(_file, (EndsCut() ? "\n" : string.Empty) + Line(bounded), Encoding.UTF8);
                _count = (_count ?? ReadAll().Count - 1) + 1;
                if (_count > Kept + (Kept / 4))
                {
                    List<GitHubActivityEntryBody> all = ReadAll();
                    string partial = _file + ".partial";
                    File.WriteAllText(partial, string.Concat(all.Skip(all.Count - Kept).Select(Line)), Encoding.UTF8);
                    File.Move(partial, _file, overwrite: true);
                    _count = Kept;
                }
            }
            catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
            {
                // The record is a convenience beside the journal, which holds the call in full.
                _count = null;
            }
        }
    }

    /// <summary>The entries, newest first, for <paramref name="request"/>'s repository and model.</summary>
    public GitHubActivityBody List(GitHubActivityListBody request)
    {
        ArgumentNullException.ThrowIfNull(request);
        int limit = Math.Clamp(request.Limit ?? 50, 1, 500);
        List<GitHubActivityEntryBody> all;
        lock (_gate)
        {
            all = ReadAll();
        }

        GitHubActivityEntryBody[] matching = [.. Enumerable.Reverse(all).Where(entry =>
            (request.Repository is null || string.Equals(entry.Repository, request.Repository, StringComparison.OrdinalIgnoreCase))
            && (request.Model is null || string.Equals(entry.Model, request.Model, StringComparison.OrdinalIgnoreCase)))];
        return new GitHubActivityBody([.. matching.Take(limit)], matching.Length, Kept);
    }

    /// <summary>Empties the record; only the owner does.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            if (File.Exists(_file))
            {
                File.Delete(_file);
            }

            _count = 0;
        }

        Changed?.Invoke(GitHubChanges.Activity);
    }

    /// <summary>Whether the file's last line was cut by a crash, so that the next entry starts a line of its own.</summary>
    private bool EndsCut()
    {
        if (!File.Exists(_file))
        {
            return false;
        }

        using var stream = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (stream.Length == 0)
        {
            return false;
        }

        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte() != '\n';
    }

    private List<GitHubActivityEntryBody> ReadAll()
    {
        var entries = new List<GitHubActivityEntryBody>();
        if (!File.Exists(_file))
        {
            return entries;
        }

        foreach (string line in File.ReadLines(_file))
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                if (Text(root, "at") is { } at && Text(root, "repository") is { } repository && Text(root, "what") is { } what && Text(root, "result") is { } result)
                {
                    entries.Add(new GitHubActivityEntryBody(
                        at,
                        repository,
                        what,
                        result,
                        root.TryGetProperty("write", out JsonElement write) && write.ValueKind == JsonValueKind.True,
                        Text(root, "model"),
                        Text(root, "session"),
                        root.TryGetProperty("status", out JsonElement status) && status.TryGetInt32(out int code) ? code : null,
                        Text(root, "link")));
                }
            }
            catch (JsonException)
            {
                // A line cut by a crash is skipped.
            }
        }

        return entries;
    }

    private static string Line(GitHubActivityEntryBody entry)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("at", entry.At);
            writer.WriteString("session", entry.SessionId);
            writer.WriteString("model", entry.Model);
            writer.WriteString("repository", entry.Repository);
            writer.WriteString("what", entry.What);
            writer.WriteString("result", entry.Result);
            writer.WriteBoolean("write", entry.Write);
            if (entry.Status is { } status)
            {
                writer.WriteNumber("status", status);
            }

            writer.WriteString("link", entry.Link);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    private static string Cut(string text) => text.Length <= MaxText ? text : string.Concat(text.AsSpan(0, MaxText - 1), "…");

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>An ISO 8601 time.</summary>
    public static string Iso(DateTimeOffset at) => at.ToString("O", CultureInfo.InvariantCulture);
}
