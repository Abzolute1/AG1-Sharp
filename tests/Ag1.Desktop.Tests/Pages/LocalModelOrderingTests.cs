using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;
using static Ag1.Desktop.Tests.Pages.LocalModelPageSetup;

namespace Ag1.Desktop.Tests.Pages;

public sealed class LocalModelOrderingTests
{
    [Fact]
    public async Task An_old_list_cannot_rewind_a_transfer_and_a_later_refresh_drops_missing_rows()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        DownloadRow row = Assert.Single(page.Downloads);
        _ = host.On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ =>
        {
            page.Follow(LocalModelSamples.Downloading with { BytesDone = 5_550_000_000 });
            return LocalModelSamples.Backends;
        });
        await page.LoadAsync(Ct);
        Assert.Same(row, Assert.Single(page.Downloads));
        Assert.Equal(5_550_000_000, row.Body.BytesDone);

        _ = host.On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ => LocalModelSamples.Backends)
            .On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([]));
        await page.LoadAsync(Ct);
        Assert.False(page.HasDownloads);
        page.Follow(LocalModelSamples.Downloading);
        Assert.Empty(page.Downloads);
    }

    [Fact]
    public async Task A_transfer_arriving_during_a_read_keeps_an_otherwise_empty_page_visible()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        _ = host.On<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, _ => new LocalModelListBody([], [], string.Empty, LocalModelSamples.Machine))
            .On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([]))
            .On<EmptyBody, BackendListBody>(LocalMethods.BackendList, _ =>
            {
                page.Follow(LocalModelSamples.Downloading);
                return LocalModelSamples.Backends;
            });
        await page.LoadAsync(Ct);
        Assert.True(page.IsReady);
        await page.CancelAsync(Assert.Single(page.Downloads), Ct);
        Assert.True(page.IsEmpty);
    }

    [Fact]
    public async Task Cancelling_a_download_restores_its_button_and_ignores_late_progress()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.Catalog.ToggleAsync(Ct);
        CatalogRow row = page.Catalog.Recommended[1];
        await page.Catalog.DownloadAsync(row, Ct);
        Assert.False(row.CanDownload);
        DownloadRow transfer = Assert.Single(page.Downloads);
        await page.CancelAsync(transfer, Ct);
        Assert.True(row.CanDownload);
        page.Follow(LocalModelSamples.Downloading);
        Assert.Empty(page.Downloads);
        int sent = host.Sent.Count;
        await page.CancelAsync(transfer, Ct);
        Assert.Equal(sent, host.Sent.Count);
        DownloadBody retry = LocalModelSamples.Downloading with { Id = "retry" };
        _ = host.On<HuggingFaceDownloadBody, DownloadBody>(LocalMethods.HuggingFaceDownload, _ => retry)
            .On<EmptyBody, DownloadListBody>(LocalMethods.DownloadList, _ => new DownloadListBody([]));
        await page.Catalog.DownloadAsync(row, Ct);
        page.Follow(retry with { Stage = DownloadStages.Ready });
        Assert.True(row.InLibrary);
        Assert.False(row.IsStarted);
        Assert.False(row.CanDownload);
        Assert.Empty(page.Downloads);
    }

    [Fact]
    public async Task A_download_that_finishes_while_being_stopped_is_never_discarded()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        _ = host.On<DownloadRefBody, DownloadBody>(LocalMethods.DownloadCancel, _ => LocalModelSamples.Downloading with { Stage = DownloadStages.Ready });
        await page.CancelAsync(Assert.Single(page.Downloads), Ct);
        Assert.Empty(page.Downloads);
        Assert.DoesNotContain(host.Sent, static item => item.Method is LocalMethods.DownloadDiscard);
    }

    [Fact]
    public async Task A_read_only_connection_cannot_change_a_model_or_start_or_stop_a_download()
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make(owner: false);
        await page.LoadAsync(Ct);
        await page.Catalog.ToggleAsync(Ct);
        int count = host.Sent.Count;
        await page.Catalog.DownloadAsync(page.Catalog.Recommended[0], Ct);
        await page.PauseOrResumeAsync(page.Downloads[0], Ct);
        await page.CancelAsync(page.Downloads[0], Ct);
        LocalModelRow row = page.Models[0];
        Assert.False(await page.WriteAsync(row, "threads", "4", Ct));
        Assert.False(await page.ResetAsync(row, Ct));
        await page.ForgetAsync(row, Ct);
        Assert.False(row.IsForgetting);
        Assert.Equal(count, host.Sent.Count);
    }

    [Fact]
    public async Task Changing_the_reference_invalidates_old_files_and_outstanding_lookups()
    {
        var host = new DelayedSettingsCalls();
        LocalModelSamples.Install(host.Calls);
        ModelCatalog catalog = new LocalModelsViewModel(host, new InlineUi()).Catalog;
        catalog.Reference = "old/model";
        await catalog.ResolveAsync(Ct);
        CatalogRow stale = catalog.Resolved[0];
        TaskCompletionSource<object> reply = host.Delay(LocalMethods.HuggingFaceResolve);
        Task first = catalog.ResolveAsync(Ct);
        catalog.Reference = "new/model";
        Assert.False(catalog.IsReading);
        Assert.Empty(catalog.Resolved);
        await catalog.DownloadAsync(stale, Ct);
        Assert.DoesNotContain(host.Calls.Sent, static item => item.Method is LocalMethods.HuggingFaceDownload);
        await catalog.ResolveAsync(Ct);
        reply.SetResult(new HuggingFaceResolvedBody("old/model", [], null));
        await first;
        Assert.StartsWith("Qwen/", catalog.Repository, StringComparison.Ordinal);
        Assert.Equal(2, catalog.Resolved.Count);
        Assert.False(catalog.HasProblem);
    }

    [Fact]
    public async Task An_earlier_setting_reply_cannot_erase_new_typing_or_reorder_saves()
    {
        var host = new DelayedSettingsCalls();
        LocalModelSamples.Install(host.Calls);
        var page = new LocalModelsViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        LocalModelRow model = page.Models[0];
        await page.ToggleAsync(model, Ct);
        LocalSettingRow context = model.Main[0];
        LocalSettingRow layers = model.Main[1];
        context.Text = "32,768";
        TaskCompletionSource<object> reply = host.Delay(LocalMethods.SettingsWrite);
        Task<bool> one = page.WriteAsync(model, context, Ct);
        layers.Text = "13";
        Task<bool> two = page.WriteAsync(model, layers, Ct);
        context.Text = "98,304";
        Assert.False(one.IsCompleted);
        Assert.False(two.IsCompleted);
        Assert.True(model.IsBusy);
        reply.SetResult(LocalModelSamples.SettingsOf(model.Body));
        Assert.True(await one);
        Assert.True(await two);
        Assert.Equal("98,304", context.Text);
        Assert.True(context.Edited);
        Assert.False(model.IsBusy);
        Assert.Equal("13", Assert.IsType<LocalSettingsWriteBody>(host.Calls.Sent[^1].Body).Values["gpuLayers"]);
    }

    [Theory]
    [InlineData("temperature", "0,65", "0.65")]
    [InlineData("contextLength", "65,536", "65536")]
    [InlineData("contextLength", "1,2", "1,2")]
    [InlineData("extraArguments", "1,234", "1,234")]
    public async Task Numeric_grouping_is_only_for_grouped_integer_fields(string key, string text, string expected)
    {
        (LocalModelsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        LocalModelRow model = page.Models[0];
        await page.ToggleAsync(model, Ct);
        LocalSettingRow field = model.Main.Concat(model.More).Concat(model.Advanced).Single(row => string.Equals(row.Key, key, StringComparison.Ordinal));
        field.Text = text;
        Assert.True(await page.WriteAsync(model, field, Ct));
        Assert.Equal(expected, Assert.IsType<LocalSettingsWriteBody>(host.Sent[^1].Body).Values[key]);
    }
}
