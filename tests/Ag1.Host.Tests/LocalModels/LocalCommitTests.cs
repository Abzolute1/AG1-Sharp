using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Backends;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>Temporary file sharing failures are retried. They never mean the owner's settings were empty.</summary>
public sealed class LocalCommitTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-list-");

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void A_registry_path_that_cannot_be_opened_never_becomes_a_cached_empty_library()
    {
        string path = Directory.CreateDirectory(Path.Combine(_root, "backends.json")).FullName;
        var store = new BackendStore(_root, TimeProvider.System);
        Assert.Equal(ErrorCodes.LocalSaveFailed, Assert.Throws<Ag1Exception>(() => store.List()).Code);
        Directory.Delete(path);

        string folder = Directory.CreateDirectory(Path.Combine(_root, "model")).FullName;
        File.WriteAllText(Path.Combine(folder, "llama-server.exe"), "fixture");
        BackendEntry added = new BackendStore(_root, TimeProvider.System).Add(folder, "Recovered", null).Backend;
        Assert.Equal(added, Assert.Single(store.List().Backends));
    }

    [Fact]
    public void A_failed_rename_changes_neither_the_active_list_nor_the_reopened_one()
    {
        var store = new BackendStore(_root, TimeProvider.System);
        string folder = Directory.CreateDirectory(Path.Combine(_root, "one")).FullName;
        File.WriteAllText(Path.Combine(folder, "llama-server.exe"), "fixture");
        BackendEntry added = store.Add(folder, "Before", null).Backend;
        string path = Path.Combine(_root, "backends.json");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Ag1Exception failed = Assert.Throws<Ag1Exception>(() => store.Rename(added.Id, "After"));
            Assert.Equal(ErrorCodes.LocalSaveFailed, failed.Code);
            Assert.Equal("Before", Assert.Single(store.List().Backends).Name);
        }

        Assert.Equal("Before", Assert.Single(new BackendStore(_root, TimeProvider.System).List().Backends).Name);
        Assert.Single(Directory.EnumerateFiles(_root));
        store.Rename(added.Id, "After");
        Assert.Equal("After", Assert.Single(new BackendStore(_root, TimeProvider.System).List().Backends).Name);
    }

    [Fact]
    public void A_locked_registry_is_read_again_when_available_and_not_quarantined()
    {
        var store = new BackendStore(_root, TimeProvider.System);
        string folder = Directory.CreateDirectory(Path.Combine(_root, "one")).FullName;
        File.WriteAllText(Path.Combine(folder, "llama-server.exe"), "fixture");
        BackendEntry added = store.Add(folder, "Local", null).Backend;
        string path = Path.Combine(_root, "backends.json");
        var reopened = new BackendStore(_root, TimeProvider.System);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Throws<Ag1Exception>(() => reopened.List());
        }

        Assert.Equal(added, Assert.Single(reopened.List().Backends));
        Assert.Single(Directory.EnumerateFiles(_root));
    }

    [Fact]
    public void Another_invalid_file_never_replaces_a_previous_backup()
    {
        string path = Path.Combine(_root, "backends.json");
        File.WriteAllText(path + ".unreadable", "first");
        File.WriteAllText(path, "{broken");
        var store = new BackendStore(_root, TimeProvider.System);
        Assert.Empty(store.List().Backends);

        Assert.Equal("first", File.ReadAllText(path + ".unreadable"));
        Assert.Equal(2, Directory.EnumerateFiles(_root).Count());
        Assert.Contains(Directory.EnumerateFiles(_root), file => string.Equals(File.ReadAllText(file), "{broken", StringComparison.Ordinal));
    }
}
