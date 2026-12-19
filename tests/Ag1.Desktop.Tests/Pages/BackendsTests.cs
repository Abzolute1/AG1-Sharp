using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Models → Backends against a scripted Host: the backends side by side in words, a name and a description saved in place, the
/// default chosen, removal that says first what happens to the folder and to the models pinned to it, a folder added where it lies,
/// and "Download llama.cpp" from its plan to the live download to a new backend; refusals and a window that is not the owner's.
/// </summary>
public sealed class BackendsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (BackendsViewModel Page, SampleSettingsCalls Host) Make(bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        LocalModelSamples.Install(host);
        BackendSamples.Install(host);
        return (new BackendsViewModel(host, new InlineUi()), host);
    }

    [Fact]
    public async Task The_page_shows_each_backend_with_its_build_its_source_its_pins_and_a_missing_program_plainly()
    {
        (BackendsViewModel page, _) = Make();
        Assert.True(page.IsLoading);

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal(3, page.Count);
        BackendRow tested = page.Backends[0];
        Assert.Equal(("llama.cpp b12606", "llama.cpp b12606 · CUDA 12", "Downloaded by AG1 Sharp", "No model is pinned to it", true), (tested.Name, tested.Build, tested.Source, tested.Pinned, tested.IsDefault));
        BackendRow tuned = page.Backends[1];
        Assert.Equal(("Your own folder, used where it lies", "Used by Qwen 3.6 35B-A3B", "Built with the owner's own flags"), (tuned.Source, tuned.Pinned, tuned.Description));
        BackendRow vulkan = page.Backends[2];
        Assert.True(vulkan.IsMissing);
        Assert.Equal("llama-server.exe is no longer in its folder, so models cannot run on it", vulkan.Missing);
        Assert.Equal("llama.cpp b5880 · Vulkan", vulkan.Build);
        Assert.Equal(string.Empty, tested.Missing);
        DownloadRow download = Assert.Single(page.Downloads);
        Assert.Equal(("dl-llama", "From llama.cpp's releases on GitHub · file 1 of 2"), (download.Id, download.Line));
        Assert.Equal(string.Empty, page.Refusal);
    }

    [Fact]
    public async Task A_backend_with_its_own_command_says_so_shows_its_command_and_what_removing_it_leaves()
    {
        const string Launcher = @"C:\Program Files\PowerShell\7\pwsh.exe";
        var strata = new BackendBody("4", "Strata", @"C:\Program Files\PowerShell\7", Owned: false, Present: true, IsDefault: true, PinnedModels: [], AddedUtc: new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero), Program: Launcher, Arguments: "-NoProfile -File Start-DevStrata.ps1");
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        _ = host.On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => new BackendListBody([strata, .. LocalModelSamples.Backends.Backends], "4"));

        await page.LoadAsync(Ct);
        BackendRow row = page.Backends[0];
        row.IsRemoving = true;
        var gone = new BackendRow(strata with { Present = false, Arguments = null });

        Assert.Equal((true, "Own command", "Own command"), (row.HasCommand, row.Version, row.Build));
        Assert.Equal("Starts with its own command; a model's llama.cpp settings are not passed to it", row.Source);
        Assert.Equal("\"" + Launcher + "\" -NoProfile -File Start-DevStrata.ps1", row.Command);
        Assert.Equal("Remove Strata? It is only forgotten: its program " + Launcher + " is left as it is.", row.RemoveWords);
        Assert.Contains("Starts with its own command", row.AccessibleName, StringComparison.Ordinal);
        Assert.Equal(("\"" + Launcher + "\"", "Its program " + Launcher + " is no longer there, so models cannot run on it"), (gone.Command, gone.Missing));
        Assert.Equal((false, string.Empty, "Your own folder, used where it lies"), (page.Backends[2].HasCommand, page.Backends[2].Command, page.Backends[2].Source));
        Assert.EndsWith("One started by its own command, such as Strata's launcher, is added with: ag1s local backends add-command", BackendsViewModel.Lead, StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_backend_is_the_empty_state_and_a_refused_read_says_why()
    {
        var host = new SampleSettingsCalls();
        _ = host.On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => new BackendListBody([]))
            .On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([LocalModelSamples.Downloading]));
        var empty = new BackendsViewModel(host, new InlineUi());
        await empty.LoadAsync(Ct);
        Assert.True(empty.IsEmpty);
        Assert.Empty(empty.Downloads);

        _ = host.Refuse(LocalMethods.BackendList, "The backends file could not be read");
        var failed = new BackendsViewModel(host, new InlineUi());
        await failed.LoadAsync(Ct);
        Assert.True(failed.IsFailed);
        Assert.Equal("The backends file could not be read.", failed.Problem);
    }

    [Fact]
    public async Task A_name_and_a_description_save_when_left_only_if_changed_and_an_empty_name_is_refused_here()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        BackendRow tuned = page.Backends[1];

        Assert.True(await page.RenameAsync(tuned, Ct));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.BackendRename, StringComparison.Ordinal));

        tuned.NameText = "  ";
        Assert.False(await page.RenameAsync(tuned, Ct));
        Assert.Equal(("my tuned build", "A backend needs a name. Its name was kept."), (tuned.NameText, page.Note));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.BackendRename, StringComparison.Ordinal));

        tuned.NameText = " Tuned for the 4090 ";
        Assert.True(await page.RenameAsync(tuned, Ct));
        Assert.Equal(new BackendChangeBody("tuned", "Tuned for the 4090"), host.Sent[^1].Body);
        Assert.Equal(("Tuned for the 4090", "Saved"), (page.Backends[1].Name, page.Note));

        tuned.DescriptionText = string.Empty;
        Assert.True(await page.DescribeAsync(tuned, Ct));
        Assert.Equal((LocalMethods.BackendDescribe, (object)new BackendChangeBody("tuned", string.Empty)), host.Sent[^1]);
        Assert.Equal(string.Empty, page.Backends[1].Description);
    }

    [Fact]
    public async Task Set_as_default_says_the_Hosts_words_and_moves_the_default()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        Assert.True(await page.SetDefaultAsync(page.Backends[0], Ct));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.BackendSetDefault, StringComparison.Ordinal));

        Assert.True(await page.SetDefaultAsync(page.Backends[1], Ct));
        Assert.Equal(new BackendChangeBody("tuned"), host.Sent[^1].Body);
        Assert.Equal([false, true, false], page.Backends.Select(static row => row.IsDefault));
        Assert.Equal("my tuned build is the default now; models pinned to another backend keep theirs.", page.Note);
    }

    [Fact]
    public async Task Removing_a_backend_a_model_is_pinned_to_names_the_model_asks_first_then_insists()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        BackendRow tuned = page.Backends[1];

        await page.RemoveAsync(tuned, Ct);
        Assert.True(tuned.IsRemoving);
        Assert.Equal(@"Qwen 3.6 35B-A3B is pinned to my tuned build. Remove it anyway? That model then uses the default backend. It is only forgotten: your folder C:\llama\tuned is left as it is.", tuned.RemoveWords);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.BackendRemove, StringComparison.Ordinal));

        await page.RemoveAsync(tuned, Ct);
        Assert.Equal((LocalMethods.BackendRemove, (object)new BackendRemoveBody("tuned", Force: true)), host.Sent[^1]);
        Assert.Equal(2, page.Count);
        Assert.Equal(@"my tuned build was removed from the list; its folder C:\llama\tuned was left as it is. Qwen 3.6 35B-A3B now uses the default.", page.Note);
    }

    [Fact]
    public async Task Removing_an_owned_backend_says_its_folder_is_deleted_and_needs_no_insisting()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        BackendRow tested = page.Backends[0];

        await page.RemoveAsync(tested, Ct);
        Assert.Equal(@"Remove llama.cpp b12606? Its folder C:\Users\Owner\AG1 Sharp\backends\b12606-cuda12 is deleted, since AG1 Sharp downloaded it.", tested.RemoveWords);
        await page.RemoveAsync(tested, Ct);

        Assert.Equal(new BackendRemoveBody("b12606", Force: false), host.Sent[^1].Body);
        Assert.Equal("llama.cpp b12606 was removed and its folder deleted.", page.Note);
        Assert.DoesNotContain(page.Backends, static row => string.Equals(row.Id, "b12606", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_folder_is_added_where_it_lies_and_a_refusal_is_said_plainly()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        await page.AddAsync(@"D:\llama\cpu", Ct);
        Assert.Equal(new BackendAddBody(@"D:\llama\cpu"), host.Sent[^1].Body);
        Assert.Equal("llama.cpp b6200 (CPU) was added; its folder is used where it is.", page.Note);
        Assert.Equal(4, page.Count);

        _ = host.Refuse(LocalMethods.BackendAdd, "That folder holds no llama-server.exe");
        await page.AddAsync(@"D:\empty", Ct);
        Assert.Equal("That folder holds no llama-server.exe.", page.Note);
        Assert.Equal(4, page.Count);
    }

    [Fact]
    public async Task The_plan_reads_the_tested_build_asks_GitHub_only_when_the_newest_is_chosen_and_downloads_only_on_press()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        page.Downloads.Clear();

        await page.Planner.ToggleAsync(Ct);

        Assert.True(page.Planner.IsOpen);
        Assert.Equal(new LlamaRequestBody(Latest: false), host.Sent[^1].Body);
        Assert.Equal(("llama.cpp b12606 · CUDA 12", "The build tested with this release of AG1 Sharp", "598 MB to download"), (page.Planner.Build, page.Planner.Tested, page.Planner.Size));
        Assert.Equal("Your NVIDIA driver 616.92 runs CUDA 12 builds, the fastest choice for this graphics card.", page.Planner.Reason);
        Assert.Equal(["llama-b12606-bin-win-cuda-12.4-x64.zip", "cudart-llama-bin-win-cuda-12.4-x64.zip"], page.Planner.Files, StringComparer.Ordinal);
        Assert.DoesNotContain(host.Sent, static sent => sent.Body is LlamaRequestBody { Latest: true });
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, LocalMethods.LlamaDownload, StringComparison.Ordinal));

        await page.Planner.ChooseAsync(latest: true, Ct);
        Assert.Equal((LocalMethods.LlamaPlan, (object)new LlamaRequestBody(Latest: true)), host.Sent[^1]);
        Assert.StartsWith("GitHub's newest build", page.Planner.Tested, StringComparison.Ordinal);
        Assert.Contains("saved settings", LlamaPlanner.Promise, StringComparison.Ordinal);

        await page.Planner.ChooseAsync(latest: false, Ct);
        await page.Planner.DownloadAsync(Ct);
        Assert.Equal((LocalMethods.LlamaDownload, (object)new LlamaRequestBody(Latest: false)), host.Sent[^1]);
        Assert.False(page.Planner.IsOpen);
        DownloadRow row = Assert.Single(page.Downloads);
        Assert.Equal(("llama.cpp b12606 (CUDA 12)", "Finding the file"), (row.Title, row.Left));
    }

    [Fact]
    public async Task A_download_follows_its_progress_through_verifying_and_unpacking_then_becomes_a_backend()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        DownloadRow row = page.Downloads[0];

        page.OnEvent(Progress(BackendSamples.Downloading with { BytesDone = 459_000_000, BytesPerSecond = 41_000_000, SecondsLeft = 4 }));
        Assert.Equal(("459 of 612 MB", "75%", "41.0 MB/s", "a few seconds left"), (row.Done, row.Percent, row.Speed, row.Left));
        page.OnEvent(Progress(LocalModelSamples.Downloading with { BytesDone = 1 }));
        Assert.Single(page.Downloads);

        await page.PauseOrResumeAsync(row, Ct);
        Assert.Equal((LocalMethods.DownloadCancel, (object)new DownloadRefBody("dl-llama")), host.Sent[^1]);
        Assert.Equal(("Paused", true), (row.Left, row.CanResume));
        await page.PauseOrResumeAsync(row, Ct);
        Assert.Equal(LocalMethods.DownloadResume, host.Sent[^1].Method);

        page.OnEvent(Progress(BackendSamples.Downloading with { Stage = DownloadStages.Verifying }));
        Assert.Equal("Checking the file against its published checksum", row.Left);
        page.OnEvent(Progress(BackendSamples.Downloading with { Stage = DownloadStages.Unpacking }));
        Assert.Equal("Unpacking", row.Left);
        page.OnEvent(Progress(BackendSamples.Downloading with { Stage = DownloadStages.Failed, Reason = "The archive did not match its published checksum, so it was not kept.", Resumable = false }));
        Assert.Equal(("The archive did not match its published checksum, so it was not kept.", false), (row.Failure, row.CanResume));

        _ = host.On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([]));
        page.OnEvent(Progress(BackendSamples.Downloading with { Stage = DownloadStages.Ready, Reason = "llama.cpp b12688 (CUDA 12) is ready and is the default backend.", Result = "b12688" }));
        Assert.Empty(page.Downloads);
        Assert.Equal("llama.cpp b12688 (CUDA 12) is ready and is the default backend.", page.Note);
    }

    [Fact]
    public async Task Cancelling_stops_the_download_then_forgets_it()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        await page.CancelAsync(page.Downloads[0], Ct);

        Assert.Equal([LocalMethods.DownloadCancel, LocalMethods.DownloadDiscard], host.Sent.TakeLast(2).Select(static sent => sent.Method), StringComparer.Ordinal);
        Assert.Empty(page.Downloads);
    }

    [Fact]
    public async Task A_window_that_is_not_the_owners_says_why_it_cannot_change_anything()
    {
        (BackendsViewModel page, _) = Make(owner: false);
        await page.LoadAsync(Ct);

        Assert.False(page.CanChange);
        Assert.Equal("Only the owner's window can add, change or remove backends. This window can look but not change.", page.Refusal);
    }

    [Fact]
    public async Task Removing_a_transfer_elsewhere_and_reopening_the_page_removes_its_controls()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        DownloadRow removed = Assert.Single(page.Downloads);
        _ = host.On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([LocalModelSamples.Downloading]));
        await page.LoadAsync(Ct);
        Assert.Empty(page.Downloads);
        int sent = host.Sent.Count;
        await page.PauseOrResumeAsync(removed, Ct);
        await page.CancelAsync(removed, Ct);
        Assert.Equal(sent, host.Sent.Count);
    }

    [Fact]
    public async Task Older_failures_cannot_replace_the_current_build_plan()
    {
        var host = new DelayedSettingsCalls();
        LocalModelSamples.Install(host.Calls);
        BackendSamples.Install(host.Calls);
        LlamaPlanner planner = new BackendsViewModel(host, new InlineUi()).Planner;
        TaskCompletionSource<object> old = host.Delay(LocalMethods.LlamaPlan);
        Task first = planner.ToggleAsync(Ct);
        await planner.ChooseAsync(latest: true, Ct);
        Assert.True(planner.HasPlan);
        old.SetException(new HostCallException("test", "Old error"));
        await first;
        Assert.True(planner.Latest);
        Assert.False(planner.HasProblem);
        Assert.False(planner.IsReading);
        Assert.True(planner.HasPlan);
    }

    [Fact]
    public async Task A_reader_cannot_start_or_discard_a_backend_download_or_remove_a_backend()
    {
        (BackendsViewModel page, SampleSettingsCalls host) = Make(owner: false);
        await page.LoadAsync(Ct);
        await page.Planner.ToggleAsync(Ct);
        int before = host.Sent.Count;
        await page.Planner.DownloadAsync(Ct);
        await page.PauseOrResumeAsync(page.Downloads[0], Ct);
        await page.CancelAsync(page.Downloads[0], Ct);
        await page.RemoveAsync(page.Backends[0], Ct);
        await page.AddAsync(@"D:\Tools\llama", Ct);
        Assert.Equal(before, host.Sent.Count);
        Assert.False(page.Backends[0].IsRemoving);
    }

    private static Envelope Progress(DownloadBody body) => new(EnvelopeKind.Event, 0, LocalMethods.DownloadProgress, IpcBody.Encode(body));
}
