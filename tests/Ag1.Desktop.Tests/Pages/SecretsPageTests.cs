using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// The API keys page's view model against a real Host (plan revision 90, design notes C35): an empty or
/// short key is not sent; a pasted one, trimmed, is saved and shown only by the Host's fingerprint; a removal says the key is
/// gone. Each note says what happened in words.
/// </summary>
public sealed class SecretsPageTests
{
    private const string Canary = "canary-c35-vm-0123456789abcdef";

    // Each answer is bounded, so that one that never comes fails with its place rather than holding the run (C35's full run
    // at 7b00252 stalled in this project under parallel load, cause not yet known).
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_key_is_saved_trimmed_shown_by_its_fingerprint_and_removed_and_a_short_one_is_not_sent()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        SecretsViewModel page = ui.Read(() => shell.ModelsPage!.Secrets);
        SecretEntry key = page.Anthropic;
        Assert.Same(key, page.EntryFor("anthropic"));
        Assert.Null(page.EntryFor("local"));
        Assert.Equal((false, "Not set"), ui.Read(() => (key.Present, key.StateText)));

        bool empty = await page.SaveAsync(key, "   ", Ct);
        Assert.Equal((false, "Paste a key first."), (empty, ui.Read(() => key.Note)));
        bool shortKey = await page.SaveAsync(key, " 1234567 ", Ct);
        Assert.Equal((false, "A key is at least 8 characters; nothing was saved."), (shortKey, ui.Read(() => key.Note)));

        // Denied in the dialog: nothing is saved.
        Task<bool> refusing = page.SaveAsync(key, Canary, Ct);
        ApprovalViewModel refused = await AskedAsync(shell, ui);
        Assert.Equal("Store a key?", refused.Heading);
        await shell.Approvals.DenyAsync(Ct);
        Assert.False(await refusing.WaitAsync(Bound, Ct));
        Assert.StartsWith("Nothing was saved: ", ui.Read(() => key.Note), StringComparison.Ordinal);
        Assert.False(ui.Read(() => key.Present));

        // Approved after reading, with the fingerprint shown and never the key.
        Task<bool> saving = page.SaveAsync(key, "\t" + Canary + "\r\n", Ct);
        ApprovalViewModel asked = await ApproveAsync(shell, ui);
        Assert.DoesNotContain(asked.Fields, static field => field.Text.Contains(Canary, StringComparison.Ordinal));
        Assert.True(await saving.WaitAsync(Bound, Ct));
        Assert.Matches("^Set · [0-9a-f]{8}$", ui.Read(() => key.StateText));
        Assert.Equal(("Saved. The background service uses it from the next request.", false), ui.Read(() => (key.Note, key.IsBusy)));
        string fingerprint = ui.Read(() => key.Fingerprint!);

        // Read again from the Host, as the page does each time it opens.
        await page.LoadAsync(Ct);
        Assert.Equal(fingerprint, ui.Read(() => key.Fingerprint));

        Task removing = page.RemoveAsync(key, Ct);
        Assert.Equal("Remove a key?", (await ApproveAsync(shell, ui)).Heading);
        await removing.WaitAsync(Bound, Ct);
        Assert.Equal((false, "Not set"), ui.Read(() => (key.Present, key.StateText)));
        Assert.StartsWith("Removed.", ui.Read(() => key.Note), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_github_token_is_the_pages_second_entry_and_is_saved_under_its_own_name()
    {
        // Plan revision 114, design notes C13: the github tool is offered to a session only while this is set.
        await using HostBench bench = await HostBench.StartAsync();
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        SecretsViewModel page = ui.Read(() => shell.ModelsPage!.Secrets);
        SecretEntry token = page.GitHub;

        Assert.Equal([page.Anthropic, token], page.Entries);
        Assert.Equal(("provider", "github", "GitHub token"), (token.Kind, token.Name, token.Label));
        Assert.Same(token, page.EntryFor("github"));

        Task<bool> saving = page.SaveAsync(token, Canary, Ct);
        _ = await ApproveAsync(shell, ui);
        Assert.True(await saving.WaitAsync(Bound, Ct));

        // Read again from the Host: the token is set under its own name, and the Anthropic key is not.
        await page.LoadAsync(Ct);
        Assert.Equal((true, false), ui.Read(() => (token.Present, page.Anthropic.Present)));
    }

    private static async Task<ApprovalViewModel> AskedAsync(ShellViewModel shell, InlineUi ui)
    {
        await InlineUi.UntilAsync(shell.Approvals, () => ui.Read(() => shell.Approvals.Current is not null), Ct);
        return ui.Read(() => shell.Approvals.Current!);
    }

    private static async Task<ApprovalViewModel> ApproveAsync(ShellViewModel shell, InlineUi ui)
    {
        ApprovalViewModel asked = await AskedAsync(shell, ui);
        ui.Read(() =>
        {
            asked.Viewed(0, 1_000_000, [.. asked.Fields.Select(static field => ((double)field.Index * 10, (double)field.Index * 10 + 5))]);
            return true;
        });
        await shell.Approvals.ApproveAsync(Ct);
        return asked;
    }
}
