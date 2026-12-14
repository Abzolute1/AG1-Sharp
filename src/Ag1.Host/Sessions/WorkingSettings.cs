using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel;
using Ag1.Kernel.Context.Working;

namespace Ag1.Host.Sessions;

/// <summary>
/// The owner's working-memory settings (context pass 2B), in <c>context-memory.json</c> in the data folder: a mode for a model's sessions,
/// and a session's own, which outranks its model's; Auto where neither is set. The Host alone writes the file, whole and then moved into
/// place; one it cannot read is as if empty. A setting reaches a session with the options of its next turn, so it takes effect at the next
/// prompt, and it is not part of the configuration key: changing it never discards what the provider has cached.
/// </summary>
internal sealed class WorkingSettings
{
    /// <summary>Where a setting comes from.</summary>
    public const string FromSession = "session", FromModel = "model", FromDefault = "default";

    private readonly Lock _gate = new();
    private readonly string _path;
    private WorkingSettingsFile? _state;

    /// <summary>The settings kept in <paramref name="dataDirectory"/>.</summary>
    public WorkingSettings(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _path = Path.Combine(dataDirectory, "context-memory.json");
    }

    /// <summary>Told every setting that changed.</summary>
    public Action<ContextModeBody>? OnChanged { get; set; }

    /// <summary><paramref name="options"/> with the working memory of <paramref name="session"/> under the profile the options name.</summary>
    public KernelOptions Apply(KernelOptions options, SessionId session) => options with { Working = Find(options.ModelProfile, session).Setting };

    /// <summary>The setting of a session, of a model, or the default.</summary>
    public ContextModeBody Read(ContextModeReadBody read)
    {
        ArgumentNullException.ThrowIfNull(read);
        (WorkingSetting setting, string from) = Find(read.Profile, read.SessionId);
        return new ContextModeBody(setting.Word, from, setting.Ceiling, read.Profile, read.SessionId);
    }

    /// <summary>Sets a model's or a session's working memory, or lets a session follow its model again.</summary>
    /// <exception cref="Ag1Exception">The setting is not one of the five, or names neither or both of a model and a session.</exception>
    public ContextModeBody Set(ContextModeSetBody set)
    {
        ArgumentNullException.ThrowIfNull(set);
        if ((set.Profile is null) == (set.SessionId is null))
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, "A working-memory setting is for a model or for a session: name one of them.");
        }

        WorkingSetting? setting = null;
        if (set.Mode is not null || set.Profile is not null)
        {
            setting = WorkingSetting.Parse(set.Mode, set.Ceiling, out string? problem) ?? throw new MalformedValueException(ErrorCodes.TextMalformed, problem!);
        }

        lock (_gate)
        {
            WorkingSettingsFile state = Read();
            WorkingEntry? entry = setting is null ? null : new WorkingEntry(setting.Word, setting.Ceiling);
            Write(set.Profile is { } profile
                ? state with { Models = With(state.Models, profile, entry) }
                : state with { Sessions = With(state.Sessions, set.SessionId!.Value.ToString(), entry) });
        }

        ContextModeBody body = Read(new ContextModeReadBody(set.Profile, set.SessionId));
        OnChanged?.Invoke(body);
        return body;
    }

    private (WorkingSetting Setting, string From) Find(string? profile, SessionId? session)
    {
        lock (_gate)
        {
            WorkingSettingsFile state = Read();
            if (session is { } id && state.Sessions?.GetValueOrDefault(id.ToString()) is { } own && Parsed(own) is { } mine)
            {
                return (mine, FromSession);
            }

            return profile is not null && state.Models?.GetValueOrDefault(profile) is { } model && Parsed(model) is { } theirs
                ? (theirs, FromModel)
                : (WorkingSetting.Auto, FromDefault);
        }
    }

    private static WorkingSetting? Parsed(WorkingEntry entry) => WorkingSetting.Parse(entry.Mode, entry.Ceiling, out _);

    private static Dictionary<string, WorkingEntry> With(IReadOnlyDictionary<string, WorkingEntry>? all, string key, WorkingEntry? entry)
    {
        var next = new Dictionary<string, WorkingEntry>(all ?? new Dictionary<string, WorkingEntry>(StringComparer.Ordinal), StringComparer.Ordinal);
        if (entry is null)
        {
            next.Remove(key);
        }
        else
        {
            next[key] = entry;
        }

        return next;
    }

    private WorkingSettingsFile Read()
    {
        if (_state is not null)
        {
            return _state;
        }

        try
        {
            _state = File.Exists(_path) && JsonSerializer.Deserialize(File.ReadAllBytes(_path), WorkingJsonContext.Default.WorkingSettingsFile) is { Version: 1 } read
                ? read
                : new WorkingSettingsFile(1);
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            _state = new WorkingSettingsFile(1);
        }

        return _state;
    }

    private void Write(WorkingSettingsFile state)
    {
        _state = state;
        try
        {
            string temporary = _path + ".new";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(state, WorkingJsonContext.Default.WorkingSettingsFile));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            // Kept in memory, and written whole with the next change.
        }
    }
}
