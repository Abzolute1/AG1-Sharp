using Ag1.Domain.Errors;

namespace Ag1.Host.LocalModels.Library;

/// <summary>
/// The owner's local models (owner's decisions of 2026-12-03): GGUF files used where they lie, never copied, moved or deleted, plus
/// folders watched for more. "Remove" forgets an entry and never touches its file; its saved settings stay, by identity, so the model
/// added again, or found again after a rename or a move, has them back. The Host alone writes <c>local\models.json</c>.
/// </summary>
internal sealed class ModelLibrary
{
    /// <summary>The library's file in the Host's <c>local</c> folder.</summary>
    public const string FileName = "models.json";

    private readonly Lock _gate = new();
    private readonly JsonFile<LibraryFile> _file;
    private readonly ModelInspector _inspector = new();
    private readonly TimeProvider _time;
    private readonly string _defaultDownloadFolder;

    /// <summary>The library whose file is in <paramref name="localDirectory"/>; downloads go to <paramref name="defaultDownloadFolder"/> unless a folder is watched.</summary>
    public ModelLibrary(string localDirectory, string defaultDownloadFolder, TimeProvider time)
    {
        _file = new JsonFile<LibraryFile>(Path.Combine(localDirectory, FileName), LocalJsonContext.Default.LibraryFile, static () => new LibraryFile(1), static read => read.Version == 1);
        _defaultDownloadFolder = defaultDownloadFolder;
        _time = time;
    }

    /// <summary>The folders watched for models.</summary>
    public IReadOnlyList<string> Folders
    {
        get
        {
            lock (_gate)
            {
                return _file.Value.Folders ?? [];
            }
        }
    }

    /// <summary>Where a downloaded model goes: the folder chosen, else the first watched folder, else the default.</summary>
    public string DownloadFolder
    {
        get
        {
            lock (_gate)
            {
                return _file.Value.DownloadFolder ?? (_file.Value.Folders is [string first, ..] ? first : _defaultDownloadFolder);
            }
        }
    }

    /// <summary>Whether the desktop's <c>local-server.txt</c> has been read into the library once.</summary>
    public bool ImportedLocalServer
    {
        get
        {
            lock (_gate)
            {
                return _file.Value.ImportedLocalServer;
            }
        }
    }

    /// <summary>
    /// The identity of the model the owner chose to start the local server with (D-P8-97, 2026-12-04); null when none is chosen. Whether it
    /// can run now is the service's to say: a choice is kept as made.
    /// </summary>
    public string? StartChoice
    {
        get
        {
            lock (_gate)
            {
                return _file.Value.StartModel;
            }
        }
    }

    /// <summary>Chooses the model <paramref name="id"/> to start the local server with; null clears the choice.</summary>
    /// <exception cref="Ag1Exception">With <see cref="ErrorCodes.LocalModelUnknown"/>: the library has no such model.</exception>
    public void ChooseStart(string? id)
    {
        lock (_gate)
        {
            LibraryFile state = _file.Value;
            if (id is not null && state.Models?.Any(one => string.Equals(one.Id, id, StringComparison.Ordinal)) != true)
            {
                throw new Ag1Exception(ErrorCodes.LocalModelUnknown, $"No model in the library has the id '{id}'. 'ag1s local models' lists them.");
            }

            Save(state with { StartModel = id });
        }
    }

    /// <summary>Every model, as it is on disk now; a moved file is looked for in its folder and the watched ones, and its new place kept.</summary>
    public IReadOnlyList<LibraryModel> List()
    {
        lock (_gate)
        {
            LibraryFile state = _file.Value;
            var models = new List<LibraryModel>();
            var entries = new List<LibraryEntry>();
            bool moved = false;
            foreach (LibraryEntry entry in state.Models ?? [])
            {
                LibraryModel model = View(entry, state.Folders ?? []);
                moved |= !ReferenceEquals(model.Entry, entry);
                entries.Add(model.Entry);
                models.Add(model);
            }

            if (moved)
            {
                Save(state with { Models = entries });
            }

            return models;
        }
    }

    /// <summary>The model <paramref name="id"/>, as it is on disk now.</summary>
    /// <exception cref="Ag1Exception">With <see cref="ErrorCodes.LocalModelUnknown"/>: the library has no such model.</exception>
    public LibraryModel Get(string id) => List().FirstOrDefault(model => string.Equals(model.Entry.Id, id, StringComparison.Ordinal))
        ?? throw new Ag1Exception(ErrorCodes.LocalModelUnknown, $"No model in the library has the id '{id}'. 'ag1s local models' lists them.");

    /// <summary>Adds the model file at <paramref name="path"/> where it lies; one already in the library is found again at its new place.</summary>
    /// <exception cref="Ag1Exception">It is not a model file that can be read.</exception>
    public LibraryModel Add(string path, string source = "added")
    {
        string full = Path.GetFullPath(path);
        if (!full.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            throw new Ag1Exception(ErrorCodes.LocalModelUnreadable, $"{full} is not a .gguf file. A local model is a GGUF file, such as one LM Studio or Hugging Face gives.");
        }

        if (ModelFiles.Split(full) is { Index: > 1 } split)
        {
            full = Path.Combine(Path.GetDirectoryName(full)!, $"{split.Stem}-00001-of-{split.Count:D5}.gguf");
        }

        Inspection seen = _inspector.Inspect(full);
        if (seen.Facts is not { } facts || seen.Id is not { } id)
        {
            throw new Ag1Exception(ErrorCodes.LocalModelUnreadable, $"{Path.GetFileName(full)} cannot be used: {seen.Problem}.");
        }

        if (facts.IsProjector)
        {
            throw new Ag1Exception(ErrorCodes.LocalModelUnreadable, $"{Path.GetFileName(full)} is a vision projector, not a model. Add the model it belongs to; a projector beside it is found and used with it.");
        }

        if (facts.IsAddOn)
        {
            throw new Ag1Exception(ErrorCodes.LocalModelUnreadable, $"{Path.GetFileName(full)} is an add-on of a model (a word table or a draft head), not a model. Add the model it belongs to.");
        }

        lock (_gate)
        {
            LibraryFile state = _file.Value;
            var entry = new LibraryEntry(id, full, source, _time.GetUtcNow(), new FileInfo(full).Length);
            List<LibraryEntry> entries = [.. (state.Models ?? []).Where(one => !string.Equals(one.Id, id, StringComparison.Ordinal))];
            LibraryEntry? had = state.Models?.FirstOrDefault(one => string.Equals(one.Id, id, StringComparison.Ordinal));
            entries.Add(had is null ? entry : had with { Path = full, Length = entry.Length });
            Save(state with { Models = entries, Forgotten = [.. (state.Forgotten ?? []).Where(one => !string.Equals(one, id, StringComparison.Ordinal))] });
            return View(entries[^1], state.Folders ?? []);
        }
    }

    /// <summary>
    /// Forgets the model <paramref name="id"/>; its file is never touched, and its saved settings stay. A choice to start the server with
    /// it is cleared. False when it was not there.
    /// </summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            LibraryFile state = _file.Value;
            if (state.Models?.Any(one => string.Equals(one.Id, id, StringComparison.Ordinal)) != true)
            {
                return false;
            }

            Save(state with
            {
                Models = [.. state.Models.Where(one => !string.Equals(one.Id, id, StringComparison.Ordinal))],
                Forgotten = [.. (state.Forgotten ?? []).Append(id).Distinct(StringComparer.Ordinal)],

                // A model forgotten is no longer the one the server starts with: the first that can run is, as before any choice.
                StartModel = string.Equals(state.StartModel, id, StringComparison.Ordinal) ? null : state.StartModel,
            });
            return true;
        }
    }

    /// <summary>Watches <paramref name="folder"/> too, when given, then looks through every watched folder for models not yet in the library.</summary>
    /// <exception cref="Ag1Exception">The folder does not exist.</exception>
    public IReadOnlyList<LibraryModel> Scan(string? folder)
    {
        if (folder is not null)
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (!Directory.Exists(full))
            {
                throw new Ag1Exception(ErrorCodes.LocalModelUnreadable, $"The folder {full} does not exist.");
            }

            lock (_gate)
            {
                LibraryFile state = _file.Value;
                Save(state with { Folders = [.. (state.Folders ?? []).Append(full).Distinct(StringComparer.OrdinalIgnoreCase)] });
            }
        }

        foreach (string file in Folders.SelectMany(ModelFilesIn))
        {
            FindOrAdd(file);
        }

        return List();
    }

    /// <summary>Stops watching <paramref name="folder"/>; the models found in it stay in the library until removed.</summary>
    public void ForgetFolder(string folder)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        lock (_gate)
        {
            LibraryFile state = _file.Value;
            Save(state with { Folders = [.. (state.Folders ?? []).Where(one => !string.Equals(one, full, StringComparison.OrdinalIgnoreCase))] });
        }
    }

    /// <summary>The saved settings of the model <paramref name="id"/>; empty ones when none were saved.</summary>
    public SavedSettings SettingsOf(string id)
    {
        lock (_gate)
        {
            return _file.Value.Settings is { } all && all.TryGetValue(id, out SavedSettings? saved) ? saved : new SavedSettings();
        }
    }

    /// <summary>Saves the settings of the model <paramref name="id"/>; null forgets them.</summary>
    public void SaveSettings(string id, SavedSettings? settings)
    {
        lock (_gate)
        {
            LibraryFile state = _file.Value;
            var all = new Dictionary<string, SavedSettings>(state.Settings ?? new Dictionary<string, SavedSettings>(StringComparer.Ordinal), StringComparer.Ordinal);
            if (settings is null)
            {
                all.Remove(id);
            }
            else
            {
                all[id] = settings;
            }

            Save(state with { Settings = all });
        }
    }

    /// <summary>Notes that the desktop's <c>local-server.txt</c> has been read into the library.</summary>
    public void MarkImported()
    {
        lock (_gate)
        {
            Save(_file.Value with { ImportedLocalServer = true });
        }
    }

    /// <summary>The <c>.gguf</c> files of <paramref name="folder"/> and its subfolders three deep, without later parts or projectors.</summary>
    internal static IEnumerable<string> ModelFilesIn(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        return Directory.EnumerateFiles(folder, "*.gguf", options)
            .Where(static file => !ModelFiles.IsLaterPart(file) && !Path.GetFileName(file).Contains("mmproj", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Adds a file a folder scan found, unless it is in the library already (its place is then kept) or was removed by the owner.</summary>
    private void FindOrAdd(string file)
    {
        Inspection seen = _inspector.Inspect(file);
        if (seen.Id is not { } id || seen.Facts is not { IsProjector: false, IsAddOn: false })
        {
            return;
        }

        lock (_gate)
        {
            LibraryFile state = _file.Value;
            if (state.Forgotten?.Contains(id, StringComparer.Ordinal) == true)
            {
                return;
            }

            LibraryEntry? had = state.Models?.FirstOrDefault(one => string.Equals(one.Id, id, StringComparison.Ordinal));
            if (had is not null && File.Exists(had.Path))
            {
                return;
            }

            var entry = had is null ? new LibraryEntry(id, file, "folder", _time.GetUtcNow(), new FileInfo(file).Length) : had with { Path = file };
            Save(state with { Models = [.. (state.Models ?? []).Where(one => !string.Equals(one.Id, id, StringComparison.Ordinal)), entry] });
        }
    }

    /// <summary>The model of <paramref name="entry"/> on disk; a missing file is looked for by length, then identity, beside it and in <paramref name="folders"/>.</summary>
    private LibraryModel View(LibraryEntry entry, IReadOnlyList<string> folders)
    {
        if (!File.Exists(entry.Path) && Relocate(entry, folders) is { } found)
        {
            entry = entry with { Path = found };
        }

        Inspection seen = _inspector.Inspect(entry.Path);
        string? problem = seen.Problem ?? (seen.Id is { } id && !string.Equals(id, entry.Id, StringComparison.Ordinal) ? "the file at this place is now a different model" : null);
        return new LibraryModel(entry, problem is null ? seen.Parts : [], seen.Bytes, problem is null ? seen.Facts : null, problem, problem is null ? Projectors.Beside(entry.Path) : null);
    }

    private string? Relocate(LibraryEntry entry, IReadOnlyList<string> folders)
    {
        IEnumerable<string> places = folders.Prepend(Path.GetDirectoryName(entry.Path) ?? string.Empty).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in places.SelectMany(ModelFilesIn).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (new FileInfo(candidate).Length == entry.Length && _inspector.Inspect(candidate).Id is { } id && string.Equals(id, entry.Id, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }

    private void Save(LibraryFile state)
    {
        try
        {
            _file.Write(state);
        }
        catch (IOException failed)
        {
            throw new Ag1Exception(ErrorCodes.LocalSaveFailed, "The library could not be saved: " + failed.Message, failed);
        }
    }
}
