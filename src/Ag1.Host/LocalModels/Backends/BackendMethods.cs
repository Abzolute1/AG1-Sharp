using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Library;

namespace Ag1.Host.LocalModels.Backends;

/// <summary><c>backend.list</c>, <c>.add</c>, <c>.command.add</c>, <c>.rename</c>, <c>.describe</c>, <c>.remove</c> and <c>.default.set</c>, with the models pinned to each.</summary>
internal sealed class BackendMethods(BackendStore store, ModelLibrary library)
{
    /// <summary>The store.</summary>
    public BackendStore Store => store;

    /// <summary>Every backend, newest first, with the models pinned to each.</summary>
    public BackendListBody List(string? message = null)
    {
        (IReadOnlyList<BackendEntry> backends, string? defaultId) = store.List();
        ILookup<string, string> pinned = Pins();
        return new BackendListBody(
            [.. backends.Reverse().Select(backend => new BackendBody(
                backend.Id,
                backend.Name,
                backend.Folder,
                backend.Owned,
                File.Exists(backend.ServerPath()),
                string.Equals(backend.Id, defaultId, StringComparison.Ordinal),
                [.. pinned[backend.Id]],
                backend.AddedUtc,
                backend.Description,
                backend.Version,
                backend.Flavour,
                backend.Program,
                backend.Arguments))],
            defaultId,
            message);
    }

    /// <summary>Adds a folder by reference.</summary>
    public BackendListBody Add(BackendAddBody add)
    {
        ArgumentNullException.ThrowIfNull(add);
        if (!Path.IsPathFullyQualified(add.Path))
        {
            throw new Ag1Exception(ErrorCodes.LocalBackendRefused, $"A backend is named by its folder's full path, starting with its drive; '{add.Path}' is not one.");
        }

        (BackendEntry backend, bool added) = store.Add(add.Path, add.Name, add.Description);
        return List(added ? $"{backend.Name} was added; its folder is used where it is." : $"{backend.Folder} is already the backend {backend.Name}.");
    }

    /// <summary>Adds a backend started by its own command (owner only: the desktop later runs that program with the owner's rights).</summary>
    public BackendListBody AddCommand(BackendCommandBody add)
    {
        ArgumentNullException.ThrowIfNull(add);
        (BackendEntry backend, bool added) = store.AddCommand(add.Program, add.Arguments, add.Name, add.Description);
        return List(added ? $"{backend.Name} was added; it starts with its own command, and a model's llama.cpp settings are not passed to it." : $"That command is already the backend {backend.Name}.");
    }

    /// <summary>Names a backend.</summary>
    public BackendListBody Rename(BackendChangeBody change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return List($"The backend is now called {store.Rename(change.Id, change.Text).Name}.");
    }

    /// <summary>Describes a backend.</summary>
    public BackendListBody Describe(BackendChangeBody change)
    {
        ArgumentNullException.ThrowIfNull(change);
        BackendEntry backend = store.Describe(change.Id, change.Text);
        return List(backend.Description is null ? $"{backend.Name} has no description now." : $"{backend.Name} is described.");
    }

    /// <summary>Makes a backend the default.</summary>
    public BackendListBody SetDefault(BackendChangeBody change)
    {
        ArgumentNullException.ThrowIfNull(change);
        store.SetDefault(change.Id);
        return List($"{store.Find(change.Id)!.Name} is the default now; models pinned to another backend keep theirs.");
    }

    /// <summary>Removes a backend, unless models are pinned to it and the owner did not insist.</summary>
    public BackendListBody Remove(BackendRemoveBody remove)
    {
        ArgumentNullException.ThrowIfNull(remove);
        (_, string message) = store.Remove(remove.Id, remove.Force, [.. Pins()[remove.Id]]);
        return List(message);
    }

    /// <summary>The backend pinned to model <paramref name="id"/> while it exists; null for the default.</summary>
    public string? PinnedTo(string id) => library.SettingsOf(id).BackendId is { } pinned && store.Find(pinned) is not null ? pinned : null;

    /// <summary>The names of the library's models, by the backend pinned to each.</summary>
    private ILookup<string, string> Pins() =>
        library.List()
            .Select(model => (Backend: library.SettingsOf(model.Entry.Id).BackendId, Name: model.Facts?.Name ?? Path.GetFileNameWithoutExtension(model.Entry.Path)))
            .Where(static pin => pin.Backend is not null)
            .ToLookup(static pin => pin.Backend!, static pin => pin.Name, StringComparer.Ordinal);
}
