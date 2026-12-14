using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Models → Local models (LocalModels-v11) against a scripted Host: this PC in words, the library with its fit, a model's settings in
/// place, saving without a Save button, pinning a backend, forgetting with a question first, adding files where they lie, the live
/// download, and refusals in plain words.
/// </summary>
public sealed class LocalModelsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (LocalModelsViewModel Page, SampleSettingsCalls Host) Make(bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        LocalModelSamples.Install(host);
        return (new LocalModelsViewModel(host, new InlineUi()), host);
    }

    [Fact]
    public async Task The_page_reads_this_PC_the_library_with_its_fit_and_the_downloads_not_done()
    {
        (LocalModelsViewModel page, _) = Make();
        Assert.True(page.IsLoading);

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal(["NVIDIA GeForce RTX 4090, 24 GB video memory", "64 GB memory", "16 processor cores"], page.Machine, StringComparer.Ordinal);
        Assert.Equal(3, page.Count);
        Assert.Equal(("Qwen 3.6 35B-A3B", "Q4_K_M", "21.4 GB", StateTone.Fine), (page.Models[0].Name, page.Models[0].Quantisation, page.Models[0].Size, page.Models[0].Tone));
        Assert.Equal(StateTone.Problem, page.Models[2].Tone);
        Assert.StartsWith("Too large for the graphics card", page.Models[2].FitWords, StringComparison.Ordinal);
        DownloadRow download = Assert.Single(page.Downloads);
        Assert.Equal(("3.12 of 7.40 GB", "42%", "41.8 MB/s", "about 2 min left"), (download.Done, download.Percent, download.Speed, download.Left));
        Assert.Equal(["The default (llama.cpp b12606)", "llama.cpp b12606", "llama.cpp b6123 · my tuned build"], page.Backends, StringComparer.Ordinal);
    }

    [Fact]
    public async Task An_empty_library_is_the_empty_state_and_a_refused_read_says_why_in_plain_words()
    {
        var host = new SampleSettingsCalls();
        LocalModelSamples.Install(host);
        _ = host.On<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, _ => new LocalModelListBody([], [], "C:\\models", LocalModelSamples.Machine))
            .On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([]));
        var empty = new LocalModelsViewModel(host, new InlineUi());
        await empty.LoadAsync(Ct);
        Assert.True(empty.IsEmpty);

        _ = host.Refuse(LocalMethods.ModelList, "The models folder could not be read");
        var failed = new LocalModelsViewModel(host, new InlineUi());
        await failed.LoadAsync(Ct);
        Assert.True(failed.IsFailed);
        Assert.Equal("The models folder could not be read.", failed.Problem);

        var older = new LocalModelsViewModel(new SampleSettingsCalls(), new InlineUi());
        await older.LoadAsync(Ct);
        Assert.StartsWith("The background service on this PC is older than this window", older.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Opening_a_model_reads_its_settings_the_main_ones_first_each_with_its_plain_line()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        LocalModelRow qwen = page.Models[0];

        await page.ToggleAsync(qwen, Ct);

        Assert.True(qwen.IsOpen);
        Assert.Equal(["contextLength", "gpuLayers", "threads"], qwen.Main.Select(static setting => setting.Key), StringComparer.Ordinal);
        Assert.Contains(qwen.More, static setting => string.Equals(setting.Key, "kvCacheType", StringComparison.Ordinal) && setting.IsChoice);
        Assert.Contains(qwen.Advanced, static setting => string.Equals(setting.Key, "mmap", StringComparison.Ordinal) && setting.IsSwitch);
        LocalSettingRow context = qwen.Main[0];
        Assert.Equal("90,000", context.Text);
        Assert.Contains("Trained for 262,144.", context.Help, StringComparison.Ordinal);
        Assert.Contains((LocalMethods.SettingsRead, (object)new LocalModelRefBody("qwen36-35b")), host.Sent);
        Assert.Equal("tuned", qwen.BackendId);
    }

    [Fact]
    public async Task A_field_saves_when_left_only_if_it_changed_its_grouping_taken_out_and_says_Saved()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        LocalModelRow qwen = page.Models[0];
        await page.ToggleAsync(qwen, Ct);
        LocalSettingRow context = qwen.Main[0];

        Assert.True(await page.WriteAsync(qwen, context, Ct));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.SettingsWrite, StringComparison.Ordinal));

        context.Text = "65,536";
        Assert.True(context.Edited);
        Assert.True(await page.WriteAsync(qwen, context, Ct));

        LocalSettingsWriteBody written = Assert.IsType<LocalSettingsWriteBody>(host.Sent.Last(static sent => string.Equals(sent.Method, LocalMethods.SettingsWrite, StringComparison.Ordinal)).Body);
        Assert.Equal("65536", written.Values["contextLength"]);
        Assert.False(written.PinBackend);
        Assert.Equal("Saved", page.Note);
    }

    [Fact]
    public async Task A_backend_is_pinned_per_model_and_the_first_choice_is_the_default()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        LocalModelRow qwen = page.Models[0];
        await page.ToggleAsync(qwen, Ct);

        Assert.True(await page.PinAsync(qwen, 2, Ct));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.SettingsWrite, StringComparison.Ordinal));
        Assert.True(await page.PinAsync(qwen, 1, Ct));
        Assert.True(await page.PinAsync(qwen, 0, Ct));

        LocalSettingsWriteBody[] pins = [.. host.Sent.Where(static sent => string.Equals(sent.Method, LocalMethods.SettingsWrite, StringComparison.Ordinal)).Select(static sent => (LocalSettingsWriteBody)sent.Body)];
        Assert.Equal([("b12606", true), (null, true)], pins.Select(static pin => (pin.BackendId, pin.PinBackend)));
    }

    [Fact]
    public async Task A_backend_with_its_own_command_is_planned_as_that_command_exactly_and_the_models_settings_say_they_are_not_passed()
    {
        const string Launcher = @"C:\Program Files\PowerShell\7\pwsh.exe";
        const string Arguments = "-NoProfile -File \"C:\\strata\\Start-DevStrata.ps1\"";
        var strata = new BackendBody("strata", "Strata", @"C:\Program Files\PowerShell\7", Owned: false, Present: true, IsDefault: false, PinnedModels: ["Qwen 3.6 35B-A3B"], AddedUtc: new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero), Program: Launcher, Arguments: Arguments);
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        _ = host.On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => new BackendListBody([LocalModelSamples.Backends.Backends[0], strata], "b12606"));
        _ = host.On<LocalModelRefBody, LocalSettingsBody>(LocalMethods.SettingsRead, request => LocalModelSamples.SettingsOf(LocalModelSamples.Models.First(model => string.Equals(model.Id, request.Id, StringComparison.Ordinal))) with { BackendId = string.Equals(request.Id, "qwen36-35b", StringComparison.Ordinal) ? "strata" : null });

        Presentation.Shell.LocalLaunchPlan? plan = await LocalLaunchPlans.FromHostAsync(host, preferences: null, Ct);

        Assert.NotNull(plan);
        Assert.Equal((Launcher, Arguments, true, "qwen36-35b"), (plan.Executable, plan.Arguments, plan.OwnCommand, plan.ModelId));

        // Its program gone: the plan says so and starts nothing.
        _ = host.On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => new BackendListBody([strata with { Present = false }], "b12606"));
        Assert.Equal("The backend Strata starts with its own command, and its program " + Launcher + " is not there any more.", (await LocalLaunchPlans.FromHostAsync(host, preferences: null, Ct))!.Why);

        // The page: the model pinned to it says its llama.cpp settings are not passed; one on the llama.cpp default says nothing.
        _ = host.On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => new BackendListBody([LocalModelSamples.Backends.Backends[0], strata], "b12606"));
        await page.LoadAsync(Ct);
        await page.ToggleAsync(page.Models[0], Ct);
        Assert.Equal((LocalModelsViewModel.NotPassed, string.Empty), (page.SettingsNote(page.Models[0]), page.SettingsNote(page.Models[1])));
        Assert.Equal("Its backend starts with its own command, so these llama.cpp settings are not passed to it.", LocalModelsViewModel.NotPassed);

        // Made the default, it holds for every model that is not pinned elsewhere.
        _ = host.On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => new BackendListBody([LocalModelSamples.Backends.Backends[0], strata with { IsDefault = true }], "strata"));
        await page.LoadAsync(Ct);
        Assert.Equal(LocalModelsViewModel.NotPassed, page.SettingsNote(page.Models[1]));
    }

    [Fact]
    public async Task Forgetting_asks_first_then_leaves_the_file_where_it_lies()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        LocalModelRow llama = page.Models[2];

        await page.ForgetAsync(llama, Ct);
        Assert.True(llama.IsForgetting);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.ModelRemove, StringComparison.Ordinal));

        await page.ForgetAsync(llama, Ct);
        Assert.Contains((LocalMethods.ModelRemove, (object)new LocalModelRefBody("llama4-70b")), host.Sent);
        Assert.Equal("Llama 4 70B was forgotten. Its file is where it was.", page.Note);
    }

    [Fact]
    public async Task Model_files_are_added_where_they_lie_and_anything_not_gguf_is_said_plainly()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        await page.AddAsync([@"D:\notes\readme.txt"], Ct);
        Assert.Equal("Only .gguf model files can be added. readme.txt is not one.", page.Note);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.ModelAdd, StringComparison.Ordinal));

        await page.AddAsync([@"D:\models\Mistral-Small.gguf", @"D:\models\cover.png"], Ct);
        Assert.Contains((LocalMethods.ModelAdd, (object)new LocalPathBody(@"D:\models\Mistral-Small.gguf")), host.Sent);
        Assert.Equal("Mistral-Small.gguf was added. It is used where it lies; nothing was copied. Files that are not .gguf were left out.", page.Note);

        var visitor = new LocalModelsViewModel(new SampleSettingsCalls(owner: false), new InlineUi());
        Assert.False(visitor.CanChange);
    }

    [Fact]
    public async Task A_download_follows_the_Hosts_progress_pauses_resumes_and_leaves_the_section_when_ready()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        DownloadRow row = page.Downloads[0];

        page.OnEvent(Progress(LocalModelSamples.Downloading with { BytesDone = 5_550_000_000, BytesPerSecond = 52_300_000, SecondsLeft = 35 }));
        Assert.Equal(("5.55 of 7.40 GB", "75%", "52.3 MB/s", "about 35s left"), (row.Done, row.Percent, row.Speed, row.Left));

        await page.PauseOrResumeAsync(row, Ct);
        Assert.Equal(LocalMethods.DownloadCancel, host.Sent[^1].Method);
        Assert.True(row.CanResume);
        Assert.Equal(("Paused", string.Empty), (row.Left, row.Speed));
        await page.PauseOrResumeAsync(row, Ct);
        Assert.Equal(LocalMethods.DownloadResume, host.Sent[^1].Method);

        page.OnEvent(Progress(LocalModelSamples.Downloading with { Stage = DownloadStages.Verifying }));
        Assert.Equal("Checking the file against its published checksum", row.Left);
        page.OnEvent(Progress(LocalModelSamples.Downloading with { Stage = DownloadStages.Failed, Reason = "The file did not match its published checksum, so it was not kept.", Resumable = false }));
        Assert.Equal("The file did not match its published checksum, so it was not kept.", row.Failure);
        DownloadBody ready = LocalModelSamples.Downloading with { Stage = DownloadStages.Ready };
        _ = host.On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([ready]));
        page.OnEvent(Progress(ready));
        Assert.Empty(page.Downloads);
        Assert.Equal("Gemma 4 12B Q4_K_M is ready in your models.", page.Note);
    }

    [Fact]
    public async Task Cancelling_a_running_download_stops_it_then_forgets_it()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        await page.CancelAsync(page.Downloads[0], Ct);

        Assert.Equal([LocalMethods.DownloadCancel, LocalMethods.DownloadDiscard], host.Sent.Skip(3).Select(static sent => sent.Method), StringComparer.Ordinal);
        Assert.Empty(page.Downloads);
    }

    [Fact]
    public async Task The_recommended_list_is_read_on_opening_and_a_download_starts_only_on_its_button()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        page.Downloads.Clear();

        await page.Catalog.ToggleAsync(Ct);

        Assert.True(page.Catalog.IsOpen);
        Assert.Equal(4, page.Catalog.Recommended.Count);
        Assert.False(page.Catalog.Recommended[2].CanDownload);
        Assert.Equal("Fast all-rounder; good at code and tool use · Qwen · Licence: Apache 2.0", page.Catalog.Recommended[0].Line);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.HuggingFaceDownload, StringComparison.Ordinal));

        await page.Catalog.DownloadAsync(page.Catalog.Recommended[1], Ct);
        Assert.Equal(new HuggingFaceDownloadBody(CatalogId: "gemma4-12b-q4"), host.Sent[^1].Body);
        Assert.Single(page.Downloads);

        await page.Catalog.ResolveAsync(Ct);
        Assert.Equal("Paste a Hugging Face link, or a repository name such as Qwen/Qwen3-8B-GGUF.", page.Catalog.Problem);
        page.Catalog.Reference = " Qwen/Qwen3-8B-GGUF ";
        await page.Catalog.ResolveAsync(Ct);
        Assert.Equal(new HuggingFaceRefBody("Qwen/Qwen3-8B-GGUF"), host.Sent[^1].Body);
        Assert.Equal(2, page.Catalog.Resolved.Count);
        await page.Catalog.DownloadAsync(page.Catalog.Resolved[1], Ct);
        Assert.Equal(new HuggingFaceDownloadBody(Reference: "Qwen/Qwen3-8B-GGUF/Qwen3-8B-Q8_0.gguf"), host.Sent[^1].Body);
    }

    [Fact]
    public async Task The_server_is_planned_from_the_model_the_Host_starts_with_its_pinned_backend_and_the_Hosts_arguments()
    {
        var host = new SampleSettingsCalls();
        LocalModelSamples.Install(host);

        Presentation.Shell.LocalLaunchPlan? plan = await LocalLaunchPlans.FromHostAsync(host, preferences: null, Ct);

        Assert.NotNull(plan);
        Assert.Equal((@"C:\llama\tuned\llama-server.exe", "-c 90000 -ngl 41 -t 8 -fa on", "Qwen 3.6 35B-A3B", "qwen36-35b"), (plan.Executable, plan.Arguments, plan.Model, plan.ModelId));

        _ = host.On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => new BackendListBody([]));
        Assert.StartsWith("No llama.cpp backend is set up yet.", (await LocalLaunchPlans.FromHostAsync(host, preferences: null, Ct))!.Why, StringComparison.Ordinal);

        // A Host that says no model can start (here: no backend yet) still gets a plan that says what is missing.
        _ = host.On<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, _ => Listed(new LocalStartBody()));
        Assert.Equal(("Qwen 3.6 35B-A3B", (string?)null), ((await LocalLaunchPlans.FromHostAsync(host, preferences: null, Ct))!.Model, (await LocalLaunchPlans.FromHostAsync(host, preferences: null, Ct))!.Executable));

        Assert.Null(await LocalLaunchPlans.FromHostAsync(new SampleSettingsCalls(), preferences: null, Ct));
    }

    [Fact]
    public async Task One_model_is_chosen_across_the_rows_to_start_the_local_server_saved_in_the_Host_at_once_and_the_plan_follows_it()
    {
        var host = new SampleSettingsCalls();
        LocalModelSamples.Install(host);
        Presentation.Design.DisplayPreferences preferences = Presentation.Design.DisplayPreferences.InMemory();
        var page = new LocalModelsViewModel(host, new InlineUi()) { Preferences = preferences };
        await page.LoadAsync(Ct);

        // Before any choice: the Host's start, the first model that can run here.
        Assert.Equal([true, false, false], page.Models.Select(static row => row.Starts));
        Assert.Equal((LocalModelRow.StartsWords, string.Empty, string.Empty), (page.Models[0].StartWords, page.Models[1].StartWords, page.StartNote));
        Assert.True(page.CanChooseStart);

        Assert.True(await page.ChooseStartAsync(page.Models[1], Ct));

        Assert.Equal((LocalMethods.StartSet, (object)new LocalStartSetBody("qwen36-27b")), (host.Sent[^1].Method, host.Sent[^1].Body));
        Assert.Equal([false, true, false], page.Models.Select(static row => row.Starts));
        Assert.Equal(new LocalStartBody("qwen36-27b", "qwen36-27b"), page.Start);
        Assert.Equal("Qwen 3.6 27B starts with the local server from now on.", page.Note);
        Assert.Contains("starts with the local server", page.Models[1].AccessibleName, StringComparison.Ordinal);
        Assert.Equal(("Qwen 3.6 27B", "qwen36-27b"), ((await LocalLaunchPlans.FromHostAsync(host, preferences, Ct))!.Model, (await LocalLaunchPlans.FromHostAsync(host, preferences, Ct))!.ModelId));

        // Choosing the model already chosen sends nothing.
        int sent = host.Sent.Count;
        Assert.True(await page.ChooseStartAsync(page.Models[1], Ct));
        Assert.Equal(sent, host.Sent.Count);

        // A window that is not the owner's cannot choose.
        (LocalModelsViewModel watching, SampleSettingsCalls watched) = Make(owner: false);
        await watching.LoadAsync(Ct);
        Assert.False(watching.CanChooseStart);
        Assert.False(await watching.ChooseStartAsync(watching.Models[1], Ct));
        Assert.DoesNotContain(watched.Sent, static call => string.Equals(call.Method, LocalMethods.StartSet, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_chosen_model_that_cannot_start_and_a_running_server_with_another_model_are_said_plainly()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        _ = host.On<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, _ => Listed(new LocalStartBody("llama4-70b", "qwen36-35b", "it is too large for this PC")));
        await page.LoadAsync(Ct);

        Assert.Equal([true, false, false], page.Models.Select(static row => row.Starts));
        Assert.Equal([false, false, true], page.Models.Select(static row => row.ChosenButHeld));
        Assert.Equal(LocalModelRow.HeldWords, page.Models[2].StartWords);
        Assert.Equal("You chose Llama 4 70B, but it cannot start now: it is too large for this PC. Qwen 3.6 35B-A3B starts instead.", page.StartNote);

        // The server this desktop started runs the model that started before the choice: the page says which runs now, and when the choice applies.
        (LocalModelsViewModel running, _) = Make();
        running.Running = static () => new Presentation.Shell.LocalLaunchPlan(@"C:\llama\tuned\llama-server.exe", "-c 90000", "Qwen 3.6 35B-A3B", ModelId: "qwen36-35b");
        await running.LoadAsync(Ct);
        Assert.Equal(string.Empty, running.StartNote);
        Assert.True(await running.ChooseStartAsync(running.Models[1], Ct));
        Assert.Equal("Qwen 3.6 35B-A3B is running now. Qwen 3.6 27B starts the next time the local server starts.", running.StartNote);
    }

    [Fact]
    public async Task The_desktops_older_model_menu_choice_is_handed_to_the_Host_once_and_then_no_longer_kept()
    {
        // The first model of the library, in its order, that the older choice holds becomes the Host's start; the preference is cleared.
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        Presentation.Design.DisplayPreferences preferences = Presentation.Design.DisplayPreferences.InMemory();
        preferences.LocalMenu = ["llama4-70b", "qwen36-27b"];
        page.Preferences = preferences;
        await page.LoadAsync(Ct);

        Assert.Equal([new LocalStartSetBody("qwen36-27b")], host.Sent.Where(static call => string.Equals(call.Method, LocalMethods.StartSet, StringComparison.Ordinal)).Select(static call => call.Body));
        Assert.Null(preferences.LocalMenu);
        Assert.Equal([false, true, false], page.Models.Select(static row => row.Starts));
        await page.LoadAsync(Ct);
        _ = await LocalLaunchPlans.FromHostAsync(host, preferences, Ct);
        Assert.Single(host.Sent, static call => string.Equals(call.Method, LocalMethods.StartSet, StringComparison.Ordinal));

        // An empty older choice hands over nothing; a choice the Host already holds is kept; both clear the preference.
        (LocalModelsViewModel empty, SampleSettingsCalls emptyHost) = Make();
        Presentation.Design.DisplayPreferences none = Presentation.Design.DisplayPreferences.InMemory();
        none.LocalMenu = [];
        empty.Preferences = none;
        await empty.LoadAsync(Ct);
        Assert.Equal((0, (IReadOnlyList<string>?)null), (emptyHost.Sent.Count(static call => string.Equals(call.Method, LocalMethods.StartSet, StringComparison.Ordinal)), none.LocalMenu));

        var held = new SampleSettingsCalls();
        LocalModelSamples.Install(held);
        _ = held.On<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, _ => Listed(new LocalStartBody("llama4-70b", "llama4-70b")));
        Presentation.Design.DisplayPreferences kept = Presentation.Design.DisplayPreferences.InMemory();
        kept.LocalMenu = ["qwen36-27b"];
        Assert.Equal("Llama 4 70B", (await LocalLaunchPlans.FromHostAsync(held, kept, Ct))!.Model);
        Assert.Equal((0, (IReadOnlyList<string>?)null), (held.Sent.Count(static call => string.Equals(call.Method, LocalMethods.StartSet, StringComparison.Ordinal)), kept.LocalMenu));

        // A window that is not the owner's hands over nothing and keeps the preference for the owner's.
        (LocalModelsViewModel watching, SampleSettingsCalls watched) = Make(owner: false);
        Presentation.Design.DisplayPreferences waiting = Presentation.Design.DisplayPreferences.InMemory();
        waiting.LocalMenu = ["qwen36-27b"];
        watching.Preferences = waiting;
        await watching.LoadAsync(Ct);
        Assert.DoesNotContain(watched.Sent, static call => string.Equals(call.Method, LocalMethods.StartSet, StringComparison.Ordinal));
        Assert.Equal(["qwen36-27b"], waiting.LocalMenu!, StringComparer.Ordinal);
    }

    [Fact]
    public async Task An_older_Host_that_keeps_no_start_model_is_planned_from_the_desktops_own_choice_as_before()
    {
        var host = new SampleSettingsCalls();
        LocalModelSamples.Install(host);
        _ = host.On<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, _ => Listed(start: null));
        Presentation.Design.DisplayPreferences preferences = Presentation.Design.DisplayPreferences.InMemory();
        var page = new LocalModelsViewModel(host, new InlineUi()) { Preferences = preferences };

        await page.LoadAsync(Ct);
        Assert.Equal([true, false, false], page.Models.Select(static row => row.Starts));
        Assert.False(page.CanChooseStart);
        Assert.Equal("Qwen 3.6 35B-A3B", (await LocalLaunchPlans.FromHostAsync(host, preferences, Ct))!.Model);

        preferences.LocalMenu = ["llama4-70b", "qwen36-27b"];
        Assert.Equal("Qwen 3.6 27B", (await LocalLaunchPlans.FromHostAsync(host, preferences, Ct))!.Model);
        Assert.Equal(["llama4-70b", "qwen36-27b"], preferences.LocalMenu!, StringComparer.Ordinal);
        await page.LoadAsync(Ct);
        Assert.Equal([false, true, false], page.Models.Select(static row => row.Starts));

        preferences.LocalMenu = [];
        Presentation.Shell.LocalLaunchPlan? none = await LocalLaunchPlans.FromHostAsync(host, preferences, Ct);
        Assert.Equal((null, LocalLaunchPlans.NoneChosen), (none!.Executable, none.Why));
        Assert.DoesNotContain(host.Sent, static call => string.Equals(call.Method, LocalMethods.StartSet, StringComparison.Ordinal));
    }

    /// <summary>The sample library with <paramref name="start"/> as the Host's start; null as a Host before 2026-12-04 answers.</summary>
    private static LocalModelListBody Listed(LocalStartBody? start) =>
        new(LocalModelSamples.Models, [@"C:\Users\Owner\Documents\models"], @"C:\Users\Owner\Documents\models", LocalModelSamples.Machine, start);

    [Fact]
    public void The_machine_line_says_only_what_the_Host_reports()
    {
        Assert.Equal(
            ["NVIDIA GeForce RTX 4090, 24 GB video memory", "64 GB memory", "16 processor cores"],
            LocalModelsViewModel.Describe(new MachineBody(68_719_476_736, 0, 0, 16, 32, [new GpuBody("NVIDIA GeForce RTX 4090", "NVIDIA", 25_769_803_776)], GpuUsed: "NVIDIA GeForce RTX 4090")),
            StringComparer.Ordinal);
        Assert.Empty(LocalModelsViewModel.Describe(new MachineBody(0, 0, 0, 0, 0, [])));
        Assert.Equal(["No graphics card a model can use", "16 GB memory"], LocalModelsViewModel.Describe(new MachineBody(17_179_869_184, 0, 0, 0, 0, [])), StringComparer.Ordinal);
    }

    private static Envelope Progress(DownloadBody body) => new(EnvelopeKind.Event, 0, LocalMethods.DownloadProgress, IpcBody.Encode(body));
}
