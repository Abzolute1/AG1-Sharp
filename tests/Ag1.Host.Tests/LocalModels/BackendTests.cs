using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Backends;
using Ag1.Host.LocalModels.Library;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.Tests.LocalModels.Support;
using Ag1.Testing.Manifest;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 4 of the local-model brief (2026-12-03): backends side by side, each named and described, its version and build read from its
/// folder; a folder the owner has is used by reference; a backend a model is pinned to is removed only when the owner insists; the
/// owner's <c>local-server.txt</c> is adopted once, by reference, with his tuned arguments as the model's settings.
/// </summary>
public sealed class BackendTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-backends-");
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 4, 0, 0, TimeSpan.Zero));

    public void Dispose() => TestManifest.DeleteFolder(_root);

    [Fact]
    public void A_folder_is_added_by_reference_with_its_version_and_build_read_from_its_files()
    {
        string folder = Build("llama-b12606-bin-win-cuda-12.4-x64", "ggml-cuda.dll", "cudart64_12.dll", "ggml-cpu-haswell.dll");
        string vulkan = Build("vulkan-build", "ggml-vulkan.dll");
        BackendStore store = Store();

        (BackendEntry first, bool added) = store.Add(folder, null, null);
        (BackendEntry again, bool addedAgain) = store.Add(Path.Combine(folder, "llama-server.exe"), "Other name", null);
        (BackendEntry second, _) = store.Add(vulkan, "Vulkan build", "For the laptop.");

        Assert.True(added);
        Assert.False(addedAgain);
        Assert.Equal(first, again);
        Assert.Equal(("1", "llama.cpp b12606 (CUDA 12)", "b12606", "CUDA 12", false, folder), (first.Id, first.Name, first.Version, first.Flavour, first.Owned, first.Folder));
        Assert.Equal(("2", "Vulkan build", "For the laptop.", (string?)null, "Vulkan"), (second.Id, second.Name, second.Description, second.Version, second.Flavour));
        Assert.Equal("1", store.List().DefaultId);
        Assert.True(File.Exists(Path.Combine(folder, "ggml-cuda.dll")));
    }

    [Fact]
    public void A_folder_without_a_server_is_refused_and_names_are_kept_short_and_plain()
    {
        BackendStore store = Store();
        string empty = Directory.CreateDirectory(Path.Combine(_root, "empty")).FullName;
        string folder = Build("build", "ggml-cpu-x64.dll");
        string id = store.Add(folder, null, null).Backend.Id;

        Ag1Exception none = Assert.Throws<Ag1Exception>(() => store.Add(empty, null, null));
        Ag1Exception blank = Assert.Throws<Ag1Exception>(() => store.Rename(id, "   "));
        Ag1Exception longName = Assert.Throws<Ag1Exception>(() => store.Rename(id, new string('x', 61)));
        BackendEntry renamed = store.Rename(id, "  Stable\n ");
        BackendEntry described = store.Describe(id, "Known good for Qwen.");
        BackendEntry plain = store.Describe(id, string.Empty);

        Assert.Equal(ErrorCodes.LocalBackendRefused, none.Code);
        Assert.Contains("holds no llama-server.exe", none.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.LocalBackendRefused, blank.Code);
        Assert.Equal(ErrorCodes.LocalBackendRefused, longName.Code);
        Assert.Equal(("Stable", "Known good for Qwen.", (string?)null, "CPU"), (renamed.Name, described.Description, plain.Description, renamed.Flavour));
    }

    [Fact]
    public void A_backend_a_model_is_pinned_to_is_removed_only_when_the_owner_insists_and_one_used_by_reference_keeps_its_folder()
    {
        BackendStore store = Store();
        string reference = Build("theirs", "ggml-vulkan.dll");
        string id = store.Add(reference, "Theirs", null).Backend.Id;

        (bool kept, string refusal) = store.Remove(id, force: false, ["Qwen3.6-35B-A3B"]);
        (bool removed, string done) = store.Remove(id, force: true, ["Qwen3.6-35B-A3B"]);

        Assert.False(kept);
        Assert.Equal("Theirs was not removed: Qwen3.6-35B-A3B is pinned to it. Pin it to another backend first, or remove it anyway and it uses the default.", refusal);
        Assert.True(removed);
        Assert.Equal($"Theirs was removed from the list; its folder {reference} was left as it is. Qwen3.6-35B-A3B now uses the default.", done);
        Assert.True(File.Exists(Path.Combine(reference, "llama-server.exe")));
        Assert.Empty(store.List().Backends);
        Assert.Null(store.List().DefaultId);
    }

    [Fact]
    public void A_downloaded_backend_is_read_from_its_marker_and_its_folder_deleted_with_it_while_the_default_moves_to_the_newest_left()
    {
        BackendStore store = Store();
        string older = store.Add(Build("older", "ggml-cuda.dll", "cudart64_12.dll"), "Older", null).Backend.Id;
        string owned = Path.Combine(store.Root, "llama.cpp-b12939-cuda-12");
        Directory.CreateDirectory(owned);
        File.WriteAllText(Path.Combine(owned, "llama-server.exe"), "x");
        File.WriteAllText(Path.Combine(owned, BackendFolders.MarkerName), """{"version":1,"tag":"b12939","flavour":"CUDA 12","assets":["llama-b12939-bin-win-cuda-12.4-x64.zip"]}""");
        BackendEntry downloaded = store.Add(owned, null, null, owned: true, makeDefault: true).Backend;

        (bool removed, string message) = store.Remove(downloaded.Id, force: false, []);

        Assert.Equal(("llama.cpp b12939 (CUDA 12)", "b12939", true), (downloaded.Name, downloaded.Version, downloaded.Owned));
        Assert.True(removed);
        Assert.Equal("llama.cpp b12939 (CUDA 12) was removed and its folder deleted.", message);
        Assert.False(Directory.Exists(owned));
        Assert.Equal(older, store.List().DefaultId);
    }

    [Fact]
    public void The_owners_local_server_file_is_adopted_once_by_reference_with_his_tuned_arguments_as_the_models_settings()
    {
        string runtime = Build("AG1W-runtime", "ggml-cuda.dll", "cudart64_12.dll");
        string model = GgufBuilder.Model("qwen35moe", "Qwen3.6-35B-A3B", layers: 2, context: 262_144)
            .U32("qwen35moe.expert_count", 256)
            .U32("qwen35moe.expert_used_count", 8)
            .Tensor("token_embd.weight", [64, 10], 64)
            .Layers(2, bytes: 64, experts: 128)
            .Write(Path.Combine(_root, "models", "Qwen3.6-35B-A3B-UD-Q4_K_XL.gguf"));
        string file = Path.Combine(_root, "desktop", "local-server.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllLines(file,
        [
            "# The local model AG1 Sharp starts when it is in use and not running. Edit freely; the port must stay 8080.",
            $"executable={Path.Combine(runtime, "llama-server.exe")}",
            $"arguments=--model \"{model}\" --alias Qwen3.6-35B-A3B-UD-Q4_K_XL --host 127.0.0.1 --port 8080 --flash-attn on --ctx-size 90000 --cache-type-k q8_0 --cache-type-v q8_0 --no-webui --jinja --parallel 1 --batch-size 256 --ubatch-size 128 --threads 12 --threads-batch 12 --n-gpu-layers 99 --n-cpu-moe 20 --kv-unified --fit off --prio 2 --reasoning-preserve",
        ]);
        var library = new ModelLibrary(Path.Combine(_root, "local"), Path.Combine(_root, "downloads"), _time);
        BackendStore store = Store();

        bool first = LocalServerImport.Run(file, library, store);
        bool second = LocalServerImport.Run(file, library, store);

        Assert.True(first);
        Assert.False(second);
        BackendEntry tuned = Assert.Single(store.List().Backends);
        Assert.Equal((LocalServerImport.OwnName, runtime, false, "CUDA 12"), (tuned.Name, tuned.Folder, tuned.Owned, tuned.Flavour));
        Assert.Equal(tuned.Id, store.List().DefaultId);
        LibraryModel imported = Assert.Single(library.List());
        Assert.Equal((model, "imported"), (imported.Entry.Path, imported.Entry.Source));
        Assert.Equal([Path.GetDirectoryName(model)!], library.Folders, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(Path.GetDirectoryName(model), library.DownloadFolder);
        SavedSettings saved = library.SettingsOf(imported.Entry.Id);
        Assert.Equal(tuned.Id, saved.BackendId);
        Assert.Equal(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [SettingCatalog.Flash] = "on",
                [SettingCatalog.Context] = "90000",
                [SettingCatalog.KvCache] = "q8_0",
                [SettingCatalog.Batch] = "256",
                [SettingCatalog.UBatch] = "128",
                [SettingCatalog.Threads] = "12",
                [SettingCatalog.GpuLayers] = "99",
                [SettingCatalog.CpuMoe] = "20",
                [SettingCatalog.Extra] = "--threads-batch 12 --kv-unified --fit off --prio 2 --reasoning-preserve",
            },
            saved.Values);

        // A new backend made the default later changes nothing of the model's settings, and its pin still wins.
        string newer = store.Add(Build("llama-b12939-bin-win-cuda-12.4-x64", "ggml-cuda.dll", "cudart64_12.dll"), null, null, makeDefault: true).Backend.Id;
        Assert.Equal(saved, library.SettingsOf(imported.Entry.Id));
        Assert.Equal(tuned.Id, store.Resolve(saved.BackendId)!.Id);
        Assert.Equal(newer, store.Resolve(null)!.Id);
    }

    [Fact]
    public void A_backend_started_by_its_own_command_is_kept_with_its_command_beside_a_file_written_before_it_existed()
    {
        // A backends.json as builds before own commands wrote it: it still reads.
        string folder = Build("llama-b12606-bin-win-cuda-12.4-x64", "ggml-cuda.dll", "cudart64_12.dll");
        string launcher = Path.Combine(folder, "pwsh.exe");
        File.WriteAllText(launcher, "x");
        Directory.CreateDirectory(Path.Combine(_root, "local"));
        File.WriteAllText(Path.Combine(_root, "local", "backends.json"), $$"""
            {
              "version": 1,
              "backends": [
                { "id": "1", "name": "llama.cpp b12606 (CUDA 12)", "folder": "{{folder.Replace("\\", "\\\\", StringComparison.Ordinal)}}", "owned": false, "version": "b12606", "flavour": "CUDA 12", "addedUtc": "2026-12-03T04:00:00+00:00" }
              ],
              "defaultId": "1",
              "next": 2
            }
            """);
        BackendStore store = Store();
        BackendEntry old = Assert.Single(store.List().Backends);
        Assert.Equal(("llama.cpp b12606 (CUDA 12)", folder, false, (string?)null), (old.Name, old.Folder, old.HasCommand, old.Program));

        (BackendEntry strata, bool added) = store.AddCommand(launcher, "  -NoProfile -File \"C:\\strata\\Start-DevStrata.ps1\"\n", "Strata", "About five times faster.");
        (BackendEntry again, bool addedAgain) = store.AddCommand(launcher, "-NoProfile -File \"C:\\strata\\Start-DevStrata.ps1\"", "Other", null);
        (BackendEntry sameFolder, bool folderAgain) = store.Add(folder, null, null);

        Assert.True(added);
        Assert.False(addedAgain);
        Assert.Equal(strata, again);
        Assert.Equal((old.Id, false), (sameFolder.Id, folderAgain));
        Assert.Equal(("2", "Strata", "About five times faster.", launcher, "-NoProfile -File \"C:\\strata\\Start-DevStrata.ps1\"", false), (strata.Id, strata.Name, strata.Description, strata.Program, strata.Arguments, strata.Owned));

        // Read again from the file: the command is kept; the old default stands until the owner makes it the default.
        BackendStore reread = Store();
        Assert.Equal([old, strata], reread.List().Backends);
        Assert.Equal(old.Id, reread.Resolve(null)!.Id);
        reread.SetDefault(strata.Id);
        Assert.Equal(launcher, Store().Resolve(null)!.ServerPath());
        Assert.Equal(old.Id, Store().Resolve(old.Id)!.Id);

        // Removing it forgets it; its program is never touched.
        (bool removed, string message) = reread.Remove(strata.Id, force: false, []);
        Assert.True(removed);
        Assert.Equal($"Strata was removed from the list; its program {launcher} was left as it is.", message);
        Assert.True(File.Exists(launcher));
    }

    [Fact]
    public void An_own_command_names_an_existing_program_by_its_full_path()
    {
        BackendStore store = Store();

        Ag1Exception relative = Assert.Throws<Ag1Exception>(() => store.AddCommand("pwsh.exe", "-File x.ps1", null, null));
        Ag1Exception missing = Assert.Throws<Ag1Exception>(() => store.AddCommand(Path.Combine(_root, "absent.exe"), null, null, null));
        Ag1Exception tooLong = Assert.Throws<Ag1Exception>(() => store.AddCommand(Build("tool", "x.dll") + "\\llama-server.exe", new string('a', BackendStore.MaxArguments + 1), null, null));
        BackendEntry plain = store.AddCommand(Path.Combine(_root, "builds", "tool", "llama-server.exe"), null, null, null).Backend;

        Assert.Equal([ErrorCodes.LocalBackendRefused, ErrorCodes.LocalBackendRefused, ErrorCodes.LocalBackendRefused], new[] { relative.Code, missing.Code, tooLong.Code });
        Assert.Contains("full path", relative.Message, StringComparison.Ordinal);
        Assert.Equal(("llama-server.exe", (string?)null, true), (plain.Name, plain.Arguments, plain.HasCommand));
        Assert.Equal(plain.Id, store.List().DefaultId);
    }

    private BackendStore Store() => new(Path.Combine(_root, "local"), _time);

    /// <summary>A llama.cpp folder with a server and <paramref name="libraries"/>, as empty files.</summary>
    private string Build(string name, params string[] libraries)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "builds", name)).FullName;
        foreach (string file in libraries.Append("llama-server.exe"))
        {
            File.WriteAllText(Path.Combine(folder, file), "x");
        }

        return folder;
    }
}
