using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Testing.Manifest;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 1 of the local-model brief (2026-12-03): a model is a GGUF file used where it lies. Adding never copies or moves it, removing
/// never touches it, a watched folder is looked through for models (not projectors, not later parts of a split model), and a model
/// renamed or moved is found again by its identity, with its saved settings.
/// </summary>
public sealed class ModelLibraryTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-library-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 4, 0, 0, TimeSpan.Zero));

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void Adding_a_model_uses_the_file_where_it_lies_and_removing_it_never_touches_the_file()
    {
        string models = Path.Combine(_root, "models");
        string file = Tiny("Coder").Write(Path.Combine(models, "coder-Q8_0.gguf"));
        ModelLibrary library = Library();

        LibraryModel added = library.Add(file);
        library.SaveSettings(added.Entry.Id, new SavedSettings(new Dictionary<string, string>(StringComparer.Ordinal) { ["contextLength"] = "8192" }));
        bool removed = library.Remove(added.Entry.Id);

        Assert.Equal((file, "added", "Coder"), (added.Entry.Path, added.Entry.Source, added.Facts!.Name));
        Assert.Equal([file], added.Parts, StringComparer.Ordinal);
        Assert.True(removed);
        Assert.Empty(library.List());
        Assert.True(File.Exists(file));
        Assert.Equal([Path.GetFileName(file)], Directory.EnumerateFiles(models).Select(Path.GetFileName), StringComparer.Ordinal);
        Assert.Equal("8192", library.SettingsOf(added.Entry.Id).Values!["contextLength"]);
        Assert.Equal(added.Entry.Id, library.Add(file).Entry.Id);
    }

    [Fact]
    public void A_renamed_model_is_found_again_by_its_identity_with_its_settings()
    {
        string file = Tiny("Renamed").Write(Path.Combine(_root, "a", "first-name.gguf"));
        ModelLibrary library = Library();
        string id = library.Add(file).Entry.Id;
        library.SaveSettings(id, new SavedSettings(BackendId: "b1"));

        string renamed = Path.Combine(_root, "a", "second-name.gguf");
        File.Move(file, renamed);
        LibraryModel found = Assert.Single(library.List());

        Assert.Equal((id, renamed), (found.Entry.Id, found.Entry.Path));
        Assert.False(found.Missing);
        Assert.Equal("b1", library.SettingsOf(id).BackendId);

        // A fresh library reads the new place from its file.
        Assert.Equal(renamed, Assert.Single(Library().List()).Entry.Path);
    }

    [Fact]
    public void A_model_moved_out_of_sight_is_missing_and_says_so()
    {
        string file = Tiny("Gone").Write(Path.Combine(_root, "b", "gone.gguf"));
        ModelLibrary library = Library();
        library.Add(file);
        File.Move(file, Path.Combine(_root, "gone-elsewhere.gguf"));

        LibraryModel missing = Assert.Single(library.List());

        Assert.True(missing.Missing);
        Assert.Equal("the file is not there", missing.Problem);
    }

    [Fact]
    public void Identity_is_the_same_for_the_same_bytes_and_differs_when_the_end_of_the_file_does()
    {
        byte[] model = Tiny("Same").Build();
        byte[] other = Tiny("Same").Tail(new byte[2_000_000]).Build();
        byte[] changed = (byte[])other.Clone();
        changed[^1] = 1;

        Assert.Equal(ModelFiles.Identity(new MemoryStream(model), model.Length), ModelFiles.Identity(new MemoryStream(model), model.Length));
        Assert.NotEqual(ModelFiles.Identity(new MemoryStream(other), other.Length), ModelFiles.Identity(new MemoryStream(changed), changed.Length), StringComparer.Ordinal);
        Assert.Matches("^[0-9a-f]{16}$", ModelFiles.Identity(new MemoryStream(model), model.Length));
    }

    [Fact]
    public void A_watched_folder_gives_its_models_with_their_projectors_but_not_projectors_or_later_parts_alone()
    {
        string folder = Path.Combine(_root, "watched");
        string vision = Tiny("Vision").Write(Path.Combine(folder, "vision", "Vision-Q4_K_M.gguf"));
        string projector = new GgufBuilder().Text("general.architecture", "clip").Text("general.type", "mmproj").Tensor("v.weight", [4], 32).Write(Path.Combine(folder, "vision", "mmproj-Vision-F16.gguf"));
        string first = Tiny("Split").Tail([1]).Write(Path.Combine(folder, "split", "Split-Q4_K_M-00001-of-00002.gguf"));
        Tiny("Split").Tail([2]).Write(Path.Combine(folder, "split", "Split-Q4_K_M-00002-of-00002.gguf"));
        ModelLibrary library = Library();

        IReadOnlyList<LibraryModel> found = library.Scan(folder);

        Assert.Equal([folder], library.Folders, StringComparer.Ordinal);
        Assert.Equal([first, vision], found.Select(static model => model.Entry.Path).Order(StringComparer.OrdinalIgnoreCase), StringComparer.Ordinal);
        Assert.Equal(projector, found.Single(model => string.Equals(model.Entry.Path, vision, StringComparison.Ordinal)).Projector);
        LibraryModel split = found.Single(model => string.Equals(model.Entry.Path, first, StringComparison.Ordinal));
        Assert.Equal(2, split.Parts.Count);
        Assert.Equal(split.Parts.Sum(static part => new FileInfo(part).Length), split.Bytes);
        Assert.All(found, static model => Assert.Equal("folder", model.Entry.Source));
    }

    [Fact]
    public void A_model_the_owner_removed_is_not_added_again_by_a_scan_but_is_by_hand()
    {
        string folder = Path.Combine(_root, "watched");
        string file = Tiny("Unwanted").Write(Path.Combine(folder, "unwanted.gguf"));
        ModelLibrary library = Library();
        string id = Assert.Single(library.Scan(folder)).Entry.Id;

        library.Remove(id);

        Assert.Empty(library.Scan(null));
        Assert.Equal(id, library.Add(file).Entry.Id);
        Assert.Single(library.Scan(null));
    }

    [Fact]
    public void A_file_that_is_not_a_model_is_refused_in_words_and_a_projector_is_pointed_to_its_model()
    {
        string notes = Path.Combine(_root, "notes.gguf");
        File.WriteAllText(notes, "not a model");
        string projector = new GgufBuilder().Text("general.architecture", "clip").Tensor("v.weight", [4], 32).Write(Path.Combine(_root, "mmproj-x.gguf"));
        ModelLibrary library = Library();

        Ag1Exception unreadable = Assert.Throws<Ag1Exception>(() => library.Add(notes));
        Ag1Exception isProjector = Assert.Throws<Ag1Exception>(() => library.Add(projector));
        Ag1Exception text = Assert.Throws<Ag1Exception>(() => library.Add(Path.Combine(_root, "readme.txt")));

        Assert.Equal(ErrorCodes.LocalModelUnreadable, unreadable.Code);
        Assert.Equal("notes.gguf cannot be used: it could not be read as a model: it is not a GGUF file.", unreadable.Message);
        Assert.Contains("is a vision projector, not a model", isProjector.Message, StringComparison.Ordinal);
        Assert.Contains("is not a .gguf file", text.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_model_chosen_to_start_the_server_is_kept_in_the_library_file_and_forgotten_with_the_model()
    {
        ModelLibrary library = Library();
        string first = library.Add(Tiny("First").Write(Path.Combine(_root, "models", "first.gguf"))).Entry.Id;
        string second = library.Add(Tiny("Second").Write(Path.Combine(_root, "models", "second.gguf"))).Entry.Id;

        Assert.Null(library.StartChoice);
        library.ChooseStart(second);
        Ag1Exception unknown = Assert.Throws<Ag1Exception>(() => library.ChooseStart("0000000000000000"));

        Assert.Equal(ErrorCodes.LocalModelUnknown, unknown.Code);
        Assert.Equal(second, library.StartChoice);
        Assert.Equal(second, Library().StartChoice);

        // Forgetting another model keeps the choice; forgetting the chosen one clears it.
        Assert.True(library.Remove(first));
        Assert.Equal(second, Library().StartChoice);
        Assert.True(library.Remove(second));
        Assert.Null(Library().StartChoice);
    }

    private static GgufBuilder Tiny(string name) =>
        GgufBuilder.Model("llama", name, layers: 2).Tensor("token_embd.weight", [64, 10], 64).Layers(2, bytes: 64);

    private ModelLibrary Library() => new(Path.Combine(_root, "data", "local"), Path.Combine(_root, "downloads"), _time);
}
