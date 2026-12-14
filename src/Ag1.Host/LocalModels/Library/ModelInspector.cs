using System.Collections.Concurrent;
using Ag1.Host.LocalModels.Gguf;

namespace Ag1.Host.LocalModels.Library;

/// <summary>
/// Reads what a model file is, once per version of the file: its identity, its parts, its size and its header's facts. A file is read
/// again only when its length or its last write changes, so listing a library of 20 GB files reads nothing twice.
/// </summary>
internal sealed class ModelInspector
{
    private readonly ConcurrentDictionary<string, (long Length, DateTime Written, Inspection Seen)> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The file at <paramref name="path"/>: what it is, or why it could not be read.</summary>
    public Inspection Inspect(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            return new Inspection(null, [], 0, null, "the file is not there");
        }

        if (_seen.TryGetValue(path, out var cached) && cached.Length == file.Length && cached.Written == file.LastWriteTimeUtc)
        {
            return cached.Seen;
        }

        Inspection seen = Read(path);
        _seen[path] = (file.Length, file.LastWriteTimeUtc, seen);
        return seen;
    }

    private static Inspection Read(string path)
    {
        IReadOnlyList<string> parts;
        try
        {
            parts = ModelFiles.Parts(path);
        }
        catch (FileNotFoundException missing)
        {
            return new Inspection(null, [], 0, null, missing.Message);
        }

        try
        {
            string id = ModelFiles.Identity(path);
            List<GgufHeader> headers = [.. parts.Select(GgufReader.Read)];
            long bytes = parts.Sum(static part => new FileInfo(part).Length);
            return new Inspection(id, parts, bytes, GgufFacts.From(Path.GetFileName(path), headers), null);
        }
        catch (GgufException unreadable)
        {
            return new Inspection(null, parts, 0, null, "it could not be read as a model: " + unreadable.Message);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            return new Inspection(null, parts, 0, null, "it could not be opened: " + failed.Message);
        }
    }
}
