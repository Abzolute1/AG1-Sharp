using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Ag1.Host.LocalModels;

/// <summary>
/// One of the Host's own JSON files under <c>local\</c>, read once and written whole, then moved into place, so a crash leaves the old
/// file or the new one and never half of either. A file that cannot be read is put aside as <c>.unreadable</c> (never deleted) and
/// the store starts empty; a write that fails keeps the change in memory, and throws, so the caller can say it was not saved.
/// </summary>
/// <typeparam name="T">The file's form.</typeparam>
internal sealed class JsonFile<T>
    where T : class
{
    private readonly string _path;
    private readonly JsonTypeInfo<T> _type;
    private readonly Func<T> _empty;
    private readonly Func<T, bool> _known;
    private T? _value;

    /// <summary>The file at <paramref name="path"/>, of type <paramref name="type"/>; <paramref name="empty"/> when there is none, <paramref name="known"/> to check its version.</summary>
    public JsonFile(string path, JsonTypeInfo<T> type, Func<T> empty, Func<T, bool> known)
    {
        _path = path;
        _type = type;
        _empty = empty;
        _known = known;
    }

    /// <summary>Where it lies.</summary>
    public string Path => _path;

    /// <summary>Its content, read at the first use.</summary>
    public T Value => _value ??= Load();

    /// <summary>Replaces its content and writes it.</summary>
    /// <exception cref="IOException">It could not be written; the change is kept in memory.</exception>
    public void Write(T value)
    {
        _value = value;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
        string temporary = _path + ".new";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(value, _type));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (UnauthorizedAccessException denied)
        {
            throw new IOException($"{_path} could not be written: {denied.Message}", denied);
        }
    }

    private T Load()
    {
        if (!File.Exists(_path))
        {
            return _empty();
        }

        try
        {
            if (JsonSerializer.Deserialize(File.ReadAllBytes(_path), _type) is { } read && _known(read))
            {
                return read;
            }
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            // Put aside below.
        }

        try
        {
            File.Move(_path, _path + ".unreadable", overwrite: true);
        }
        catch (Exception kept) when (kept is IOException or UnauthorizedAccessException)
        {
            // It stays where it is; the next write replaces it.
        }

        return _empty();
    }
}
