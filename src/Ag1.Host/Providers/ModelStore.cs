using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;

namespace Ag1.Host.Providers;

/// <summary>
/// The owner's provider store in the data folder (audit 2026-12-02, P1): <c>providers.json</c>, the owner's profiles and the default
/// of new sessions, and <c>provider-choices.json</c>, the model each session was given. Each is read again when it changed on disk,
/// so that an owner's hand edit counts at the next request, and written whole and then moved into place, so that a reader never
/// sees half of it. A <c>providers.json</c> that cannot be read is never overwritten: it is the owner's, and the problem is reported
/// until it is fixed. Not thread-safe: <see cref="ModelCatalog"/> holds its lock around every call.
/// </summary>
internal sealed class ModelStore
{
    private (DateTime Written, long Length)? _profilesSeen;
    private (DateTime Written, long Length)? _choicesSeen;
    private IReadOnlyList<ProviderProfile> _profiles = [];
    private string? _default;
    private string? _problem;
    private Dictionary<string, SessionChoice> _choices = new(StringComparer.Ordinal);
    private Dictionary<string, string> _levels = new(StringComparer.Ordinal);

    /// <summary>A store in <paramref name="dataDirectory"/>.</summary>
    public ModelStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        ProfilesPath = Path.Combine(dataDirectory, "providers.json");
        ChoicesPath = Path.Combine(dataDirectory, "provider-choices.json");
    }

    /// <summary>The owner's file of profiles.</summary>
    public string ProfilesPath { get; }

    /// <summary>The Host's file of each session's choice.</summary>
    public string ChoicesPath { get; }

    /// <summary>The owner's profiles, the default and what is wrong with the file, as it stands on disk now.</summary>
    public (IReadOnlyList<ProviderProfile> Profiles, string? Default, string? Problem) Profiles()
    {
        Refresh();
        return (_profiles, _default, _problem);
    }

    /// <summary>Each session's choice, as it stands on disk now.</summary>
    public IReadOnlyDictionary<string, SessionChoice> Choices()
    {
        RefreshChoices();
        return _choices;
    }

    /// <summary>The reasoning level the owner gives new sessions of each model, by the profile's id, as it stands on disk now.</summary>
    public IReadOnlyDictionary<string, string> Levels()
    {
        RefreshChoices();
        return _levels;
    }

    /// <summary>Sets or, with a null <paramref name="level"/>, drops the reasoning level of new sessions of <paramref name="profile"/>.</summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    public void WriteLevel(string profile, string? level)
    {
        RefreshChoices();
        var next = new Dictionary<string, string>(_levels, StringComparer.Ordinal);
        if (level is null ? !next.Remove(profile) : next.TryGetValue(profile, out string? had) && string.Equals(had, level, StringComparison.Ordinal))
        {
            return;
        }

        if (level is not null)
        {
            next[profile] = level;
        }

        WriteChoices(_choices, next);
    }

    /// <summary>Writes the owner's profiles and the default.</summary>
    /// <exception cref="Ag1Exception">With <c>AG1-PRV-007</c>: the file on disk cannot be read, and is left for the owner to fix.</exception>
    /// <exception cref="IOException">The file could not be written.</exception>
    public void WriteProfiles(IReadOnlyList<ProviderProfile> profiles, string? defaultId)
    {
        Refresh();
        if (_problem is { } problem)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"{problem} Nothing was changed: fix or remove '{ProfilesPath}' first.");
        }

        Replace(ProfilesPath, ProfileCodec.Write(profiles, defaultId));
        (_profiles, _default, _profilesSeen) = (profiles, defaultId, Stamp(ProfilesPath));
    }

    /// <summary>Sets or, with a null <paramref name="choice"/>, drops one session's choice.</summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    public void WriteChoice(SessionId session, SessionChoice? choice)
    {
        RefreshChoices();
        var next = new Dictionary<string, SessionChoice>(_choices, StringComparer.Ordinal);
        string key = session.ToString();
        if (choice is null ? !next.Remove(key) : next.TryGetValue(key, out SessionChoice? had) && had == choice)
        {
            return;
        }

        if (choice is not null)
        {
            next[key] = choice;
        }

        WriteChoices(next, _levels);
    }

    private void WriteChoices(Dictionary<string, SessionChoice> choices, Dictionary<string, string> levels)
    {
        var body = new ChoicesFileBody(ProviderFileBody.CurrentVersion, choices, levels.Count == 0 ? null : levels);
        Replace(ChoicesPath, JsonSerializer.SerializeToUtf8Bytes(body, ProviderJsonContext.Default.ChoicesFileBody));
        (_choices, _levels, _choicesSeen) = (choices, levels, Stamp(ChoicesPath));
    }

    private static (DateTime, long)? Stamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
    }

    /// <summary>Writes <paramref name="bytes"/> beside <paramref name="path"/> and moves them into its place.</summary>
    private static void Replace(string path, byte[] bytes)
    {
        string temporary = path + ".new";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
    }

    private void Refresh()
    {
        (DateTime, long)? now = Stamp(ProfilesPath);
        if (now == _profilesSeen && _profilesSeen is not null)
        {
            return;
        }

        _profilesSeen = now;
        if (now is null)
        {
            (_profiles, _default, _problem) = ([], null, null);
            return;
        }

        try
        {
            (_profiles, _default) = ProfileCodec.Read(File.ReadAllBytes(ProfilesPath), $"'{ProfilesPath}'");
            _problem = null;
        }
        catch (Ag1Exception invalid)
        {
            (_profiles, _default, _problem) = ([], null, invalid.Message);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            (_profiles, _default, _problem, _profilesSeen) = ([], null, $"'{ProfilesPath}' cannot be read ({unreadable.Message}).", null);
        }
    }

    private void RefreshChoices()
    {
        (DateTime, long)? now = Stamp(ChoicesPath);
        if (now == _choicesSeen && _choicesSeen is not null)
        {
            return;
        }

        try
        {
            ChoicesFileBody? file = JsonSerializer.Deserialize(File.ReadAllBytes(ChoicesPath), ProviderJsonContext.Default.ChoicesFileBody);
            if (file is not { Version: ProviderFileBody.CurrentVersion, Sessions: not null }
                || file.Sessions.Any(static pair => !SessionId.TryParse(pair.Key, out _) || string.IsNullOrWhiteSpace(pair.Value?.Profile)))
            {
                throw new JsonException("Missing or invalid session choices.");
            }

            _choices = new Dictionary<string, SessionChoice>(file.Sessions, StringComparer.Ordinal);
            _levels = new Dictionary<string, string>(file.Levels ?? new Dictionary<string, string>(StringComparer.Ordinal), StringComparer.Ordinal);
            _choicesSeen = now;
        }
        catch (FileNotFoundException)
        {
            _choicesSeen = null;
            _choices = new Dictionary<string, SessionChoice>(StringComparer.Ordinal);
            _levels = new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            _choicesSeen = null;
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, $"Saved model choices could not be read. Restore or repair '{ChoicesPath}' before continuing. No choices were changed.", unreadable);
        }
    }
}
