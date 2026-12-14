using System.Globalization;
using Ag1.Domain.Errors;

namespace Ag1.Host.LocalModels.Backends;

/// <summary>
/// The llama.cpp backends side by side (owner's decisions of 2026-12-03): every build downloaded is kept in a folder of its own under
/// <c>local\backends</c>, never overwritten, so the owner can go back to the last one when a new one has day-one bugs; a folder the
/// owner already has (his tuned build) is used by reference, never copied. Each has a name and a short description. A backend a model
/// is pinned to is removed only when the owner insists, and the answer names the models. Removing a downloaded backend deletes its
/// folder, which the Host made; removing one used by reference only forgets it.
/// </summary>
internal sealed class BackendStore
{
    /// <summary>The longest name.</summary>
    public const int MaxName = 60;

    /// <summary>The longest description.</summary>
    public const int MaxDescription = 240;

    /// <summary>The longest arguments of a backend started by its own command.</summary>
    public const int MaxArguments = 4000;

    private readonly Lock _gate = new();
    private readonly JsonFile<BackendsFile> _file;
    private readonly TimeProvider _time;

    /// <summary>The backends of the Host's <c>local</c> folder <paramref name="localDirectory"/>.</summary>
    public BackendStore(string localDirectory, TimeProvider time)
    {
        Root = Path.Combine(localDirectory, "backends");
        _file = new JsonFile<BackendsFile>(Path.Combine(localDirectory, "backends.json"), LocalJsonContext.Default.BackendsFile, static () => new BackendsFile(1), static read => read.Version == 1);
        _time = time;
    }

    /// <summary>The folder that holds the downloaded backends, one folder each.</summary>
    public string Root { get; }

    /// <summary>Every backend, in the order they came, and the default.</summary>
    public (IReadOnlyList<BackendEntry> Backends, string? DefaultId) List()
    {
        lock (_gate)
        {
            return (_file.Value.Backends ?? [], _file.Value.DefaultId);
        }
    }

    /// <summary>The backend <paramref name="id"/>, or null.</summary>
    public BackendEntry? Find(string id) => List().Backends.FirstOrDefault(backend => string.Equals(backend.Id, id, StringComparison.Ordinal));

    /// <summary>The backend a model runs on: the one pinned to it while it is there, else the default; null when there is none.</summary>
    public BackendEntry? Resolve(string? pinned)
    {
        (IReadOnlyList<BackendEntry> backends, string? defaultId) = List();
        return backends.FirstOrDefault(backend => string.Equals(backend.Id, pinned, StringComparison.Ordinal) && File.Exists(backend.ServerPath()))
            ?? backends.FirstOrDefault(backend => string.Equals(backend.Id, defaultId, StringComparison.Ordinal));
    }

    /// <summary>Adds the folder that holds <c>llama-server.exe</c> (or the server itself) by reference; one already added is returned as it is.</summary>
    /// <exception cref="Ag1Exception">There is no server there.</exception>
    public (BackendEntry Backend, bool Added) Add(string path, string? name, string? description, bool owned = false, bool makeDefault = false)
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (string.Equals(Path.GetFileName(folder), BackendFolders.ServerName, StringComparison.OrdinalIgnoreCase))
        {
            folder = Path.GetDirectoryName(folder)!;
        }

        if (!File.Exists(Path.Combine(folder, BackendFolders.ServerName)))
        {
            throw new Ag1Exception(ErrorCodes.LocalBackendRefused, $"{folder} holds no {BackendFolders.ServerName}. A backend is the folder of a llama.cpp build for Windows, with {BackendFolders.ServerName} in it.");
        }

        (string? version, string? flavour) = BackendFolders.Read(folder);
        lock (_gate)
        {
            BackendsFile state = _file.Value;
            if (state.Backends?.FirstOrDefault(backend => !backend.HasCommand && string.Equals(backend.Folder, folder, StringComparison.OrdinalIgnoreCase)) is { } had)
            {
                return (had, false);
            }

            string id = state.Next.ToString(CultureInfo.InvariantCulture);
            var entry = new BackendEntry(id, Name(name) ?? Named(version, flavour), Description(description), folder, owned, version, flavour, _time.GetUtcNow());
            Save(state with
            {
                Backends = [.. state.Backends ?? [], entry],
                DefaultId = makeDefault || state.DefaultId is null ? id : state.DefaultId,
                Next = state.Next + 1,
            });
            return (entry, true);
        }
    }

    /// <summary>
    /// Adds a backend started by its own command: <paramref name="program"/>, an existing file named by its full path, with
    /// <paramref name="arguments"/> exactly as given (control characters left out). The desktop later runs it with the owner's rights,
    /// so only the owner's methods reach this. One with the same program and arguments already added is returned as it is.
    /// </summary>
    /// <exception cref="Ag1Exception">The program is not a full path to an existing file, or the arguments are too long.</exception>
    public (BackendEntry Backend, bool Added) AddCommand(string program, string? arguments, string? name, string? description)
    {
        if (string.IsNullOrWhiteSpace(program) || !Path.IsPathFullyQualified(program))
        {
            throw Refused($"A backend's own command names its program by its full path, starting with its drive; '{program}' is not one.");
        }

        string path = Path.GetFullPath(program);
        if (!File.Exists(path))
        {
            throw Refused($"There is no program {path}.");
        }

        string? kept = Clean(arguments, MaxArguments);
        lock (_gate)
        {
            BackendsFile state = _file.Value;
            if (state.Backends?.FirstOrDefault(backend => string.Equals(backend.Program, path, StringComparison.OrdinalIgnoreCase) && string.Equals(backend.Arguments, kept, StringComparison.Ordinal)) is { } had)
            {
                return (had, false);
            }

            string id = state.Next.ToString(CultureInfo.InvariantCulture);
            var entry = new BackendEntry(id, Name(name) ?? Path.GetFileName(path), Description(description), Path.GetDirectoryName(path)!, Owned: false, Version: null, Flavour: null, _time.GetUtcNow(), path, kept);
            Save(state with
            {
                Backends = [.. state.Backends ?? [], entry],
                DefaultId = state.DefaultId ?? id,
                Next = state.Next + 1,
            });
            return (entry, true);
        }
    }

    /// <summary>Names the backend <paramref name="id"/>.</summary>
    public BackendEntry Rename(string id, string? name) => Change(id, backend => backend with { Name = Name(name) ?? throw Refused($"A backend's name is 1 to {MaxName} characters.") });

    /// <summary>Describes the backend <paramref name="id"/>; empty text removes the description.</summary>
    public BackendEntry Describe(string id, string? description) => Change(id, backend => backend with { Description = Description(description) });

    /// <summary>Makes the backend <paramref name="id"/> the default.</summary>
    public void SetDefault(string id)
    {
        lock (_gate)
        {
            BackendsFile state = _file.Value;
            _ = Get(state, id);
            Save(state with { DefaultId = id });
        }
    }

    /// <summary>
    /// Removes the backend <paramref name="id"/>; with models pinned to it (<paramref name="pinned"/>), only when <paramref name="force"/>
    /// is set. A downloaded one's folder is deleted; one used by reference is only forgotten. The words say what was done.
    /// </summary>
    public (bool Removed, string Message) Remove(string id, bool force, IReadOnlyList<string> pinned)
    {
        ArgumentNullException.ThrowIfNull(pinned);
        BackendEntry backend;
        lock (_gate)
        {
            BackendsFile state = _file.Value;
            backend = Get(state, id);
            if (pinned.Count > 0 && !force)
            {
                return (false, $"{backend.Name} was not removed: {Names(pinned)} {(pinned.Count == 1 ? "is" : "are")} pinned to it. Pin {(pinned.Count == 1 ? "it" : "them")} to another backend first, or remove it anyway and {(pinned.Count == 1 ? "it uses" : "they use")} the default.");
            }

            List<BackendEntry> left = [.. (state.Backends ?? []).Where(one => !string.Equals(one.Id, id, StringComparison.Ordinal))];
            string? defaultId = string.Equals(state.DefaultId, id, StringComparison.Ordinal) ? left.LastOrDefault()?.Id : state.DefaultId;
            Save(state with { Backends = left, DefaultId = defaultId });
        }

        string after = pinned.Count > 0 ? $" {Names(pinned)} now {(pinned.Count == 1 ? "uses" : "use")} the default." : string.Empty;
        if (backend.HasCommand)
        {
            return (true, $"{backend.Name} was removed from the list; its program {backend.Program} was left as it is.{after}");
        }

        if (!backend.Owned)
        {
            return (true, $"{backend.Name} was removed from the list; its folder {backend.Folder} was left as it is.{after}");
        }

        return DeleteOwned(backend.Folder)
            ? (true, $"{backend.Name} was removed and its folder deleted.{after}")
            : (true, $"{backend.Name} was removed; its folder {backend.Folder} could not be deleted now (a file in it is in use) and can be deleted by hand.{after}");
    }

    /// <summary>A name for a backend the owner did not name: <c>llama.cpp b12606 (CUDA 12)</c>.</summary>
    public static string Named(string? version, string? flavour) =>
        "llama.cpp" + (version is null ? string.Empty : " " + version) + (flavour is null ? string.Empty : " (" + flavour + ")");

    /// <summary>Deletes a folder the Host made under <see cref="Root"/>; never one anywhere else, never through a link.</summary>
    private bool DeleteOwned(string folder)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Root)) + Path.DirectorySeparatorChar;
        var directory = new DirectoryInfo(folder);
        if (!directory.FullName.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return false;
        }

        try
        {
            directory.Delete(recursive: true);
            return true;
        }
        catch (Exception busy) when (busy is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private BackendEntry Change(string id, Func<BackendEntry, BackendEntry> change)
    {
        lock (_gate)
        {
            BackendsFile state = _file.Value;
            BackendEntry changed = change(Get(state, id));
            Save(state with { Backends = [.. (state.Backends ?? []).Select(one => string.Equals(one.Id, id, StringComparison.Ordinal) ? changed : one)] });
            return changed;
        }
    }

    private static BackendEntry Get(BackendsFile state, string id) =>
        state.Backends?.FirstOrDefault(backend => string.Equals(backend.Id, id, StringComparison.Ordinal))
        ?? throw Refused($"There is no backend '{id}'. 'ag1s local backends' lists them.");

    private static string? Name(string? name) => Clean(name, MaxName);

    private static string? Description(string? description) => Clean(description, MaxDescription);

    private static string? Clean(string? text, int max)
    {
        string kept = new([.. (text ?? string.Empty).Where(static character => !char.IsControl(character))]);
        kept = kept.Trim();
        return kept.Length == 0 ? null : kept.Length <= max ? kept : throw Refused($"That is {kept.Length} characters; at most {max} are kept.");
    }

    private static string Names(IReadOnlyList<string> models) => models.Count switch
    {
        1 => models[0],
        2 => models[0] + " and " + models[1],
        _ => string.Join(", ", models.Take(models.Count - 1)) + " and " + models[^1],
    };

    private static Ag1Exception Refused(string message) => new(ErrorCodes.LocalBackendRefused, message);

    private void Save(BackendsFile state)
    {
        try
        {
            _file.Write(state);
        }
        catch (IOException failed)
        {
            throw new Ag1Exception(ErrorCodes.LocalSaveFailed, "The list of backends could not be saved: " + failed.Message, failed);
        }
    }
}
