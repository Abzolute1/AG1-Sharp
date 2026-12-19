using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Ag1.Domain.Errors;

namespace Ag1.Host.LocalModels;

/// <summary>
/// One of the Host's own JSON files under <c>local\</c>, read once and written whole, then moved into place, so a crash leaves the old
/// file or the new one and never half of either. Invalid JSON is put aside in a fresh backup and
/// the store starts empty. Failed saves leave the committed state intact unless the caller explicitly retains volatile progress.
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

    /// <summary>Commits a replacement before exposing it. Only resumable downloads retain volatile progress when persistence fails.</summary>
    /// <exception cref="IOException">The replacement could not be committed.</exception>
    public void Write(T value, bool keepOnFailure = false)
    {
        if (keepOnFailure)
        {
            _value = value;
        }

        string temporary = _path + "." + System.IO.Path.GetRandomFileName();
        bool created = false;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(file, value, _type);
                file.Flush(flushToDisk: true);
            }

            File.Move(temporary, _path, overwrite: true);
            created = false;
            _value = value;
        }
        catch (UnauthorizedAccessException denied)
        {
            throw new IOException($"{_path} could not be written: {denied.Message}", denied);
        }
        finally
        {
            if (created)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    // The original failure is the one the owner needs to see.
                }
            }
        }
    }

    private T Load()
    {
        try
        {
            if (JsonSerializer.Deserialize(File.ReadAllBytes(_path), _type) is { } read && _known(read))
            {
                return read;
            }
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            return _empty();
        }
        catch (JsonException)
        {
            // Only invalid or unsupported content is put aside. An access error may be temporary.
        }
        catch (Exception unavailable) when (unavailable is IOException or UnauthorizedAccessException)
        {
            throw Unavailable(unavailable);
        }

        string backup = _path + ".unreadable";
        if (File.Exists(backup) || Directory.Exists(backup))
        {
            backup += "." + System.IO.Path.GetRandomFileName();
        }

        try
        {
            File.Move(_path, backup, overwrite: false);
        }
        catch (Exception kept) when (kept is IOException or UnauthorizedAccessException)
        {
            throw Unavailable(kept);
        }

        return _empty();
    }

    private Ag1Exception Unavailable(Exception cause) =>
        new(ErrorCodes.LocalSaveFailed, $"Could not open {System.IO.Path.GetFileName(_path)}. The file was left in place. Check that you have access and try again.", cause);
}
