using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// The Models page (plan revision 86, design notes C31): the profiles as a real Host lists them, in words,
/// the one in use marked in words, and a Host without a model said to have none.
/// </summary>
public sealed class ModelsTests
{
    private const int TestTimeoutMs = 120_000;

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_Host_without_a_model_shows_its_profiles_in_words_and_none_in_use()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        ModelsViewModel page = ui.Read(() => shell.ModelsPage!);

        ModelCard[] cards = ui.Read(() => page.Profiles.ToArray());

        Assert.True(ui.Read(() => page.HasNone));
        Assert.Equal(["local", "anthropic", "claude-fable-5-2", "claude-sonnet-5-5", "claude-haiku-5-5"], cards.Select(static card => card.Id), StringComparer.Ordinal);
        Assert.DoesNotContain(cards, static card => card.InUse || card.InUseText.Length > 0);
        Assert.Equal(
            ("Model: local", "Runs on this machine, reached on loopback only (http://127.0.0.1:8080)", "Context window: 200,000 tokens", "Longest answer: 32,768 tokens"),
            (cards[0].ModelLine, cards[0].WhereLine, cards[0].WindowLine, cards[0].OutputLine));
        Assert.Equal(
            ("Effort: the provider's default", "Waits up to 10 min for the first output and 1 min between outputs", "Needs no key"),
            (cards[0].EffortLine, cards[0].WaitsLine, cards[0].KeyLine));
        Assert.Equal(
            ("Runs at https://api.anthropic.com", "Context window: 1,000,000 tokens", "Waits up to 2 min for the first output and 1 min between outputs", "Needs a key"),
            (cards[1].WhereLine, cards[1].WindowLine, cards[1].WaitsLine, cards[1].KeyLine));
        Assert.Equal("models.card.anthropic", cards[1].AutomationId);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task The_profile_in_use_is_marked_in_words_with_its_effort_and_its_waits()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        ModelsViewModel page = ui.Read(() => shell.ModelsPage!);
        var inUse = new ModelProfileBody("bench", ModelProtocols.OpenAiCompat, "bench-model", 8_192, 1_024, Local: true, "http://127.0.0.1:9", NeedsKey: false, 1_500, 2_000, Effort: "high");
        var other = new ModelProfileBody("other", ModelProtocols.Anthropic, "other-model", 4_096, 512, Local: false, "https://models.example.com", NeedsKey: true, 120_000, 60_000);

        ui.Read(() =>
        {
            page.Show(new ModelListBody([inUse, other], InUse: "bench"));
            return 0;
        });
        ModelCard[] cards = ui.Read(() => page.Profiles.ToArray());

        Assert.False(ui.Read(() => page.HasNone));
        Assert.Equal((true, "In use"), (cards[0].InUse, cards[0].InUseText));
        Assert.Equal((false, string.Empty), (cards[1].InUse, cards[1].InUseText));
        Assert.Equal(("Effort: high", "Waits up to 1.5 s for the first output and 2 s between outputs"), (cards[0].EffortLine, cards[0].WaitsLine));
        Assert.Equal(
            "bench; In use; Model: bench-model; Runs on this machine, reached on loopback only (http://127.0.0.1:9); Context window: 8,192 tokens; Longest answer: 1,024 tokens; Effort: high; Waits up to 1.5 s for the first output and 2 s between outputs; Needs no key",
            cards[0].AccessibleName);
        Assert.StartsWith("other; Model: other-model; Runs at https://models.example.com;", cards[1].AccessibleName, StringComparison.Ordinal);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Choosing_a_model_for_new_sessions_marks_it_in_use_at_once_without_a_restart()
    {
        // Audit 2026-12-02, P1: the picker calls model.set; the page shows what the Host answered.
        await using HostBench bench = await HostBench.StartAsync();
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        ModelsViewModel page = ui.Read(() => shell.ModelsPage!);

        ModelListBody chosen = await page.UseAsync("claude-sonnet-5-5", session: null, effort: null, TestContext.Current.CancellationToken);
        ModelCard[] cards = ui.Read(() => page.Profiles.ToArray());

        Assert.Equal(("claude-sonnet-5-5", "claude-sonnet-5-5"), (chosen.InUse, chosen.Default));
        ModelListBody changed = await page.UseAsync("claude-sonnet-5-5", session: null, effort: "xhigh", TestContext.Current.CancellationToken);
        Assert.Equal(("claude-sonnet-5-5", "xhigh"), (changed.InUse, changed.Effort));
        Assert.False(ui.Read(() => page.HasNone));
        Assert.Equal(["claude-sonnet-5-5"], cards.Where(static card => card.InUse).Select(static card => card.Id), StringComparer.Ordinal);
    }
}
