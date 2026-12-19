using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Settings' Models section (v11, stage D) over its seam, <see cref="IProviderDirectory"/>, driven by a fake that stands for the Host's
/// coming <c>provider.*</c> methods: the providers in rows, ready ones first and planned ones coming; a key sent once, trimmed, and kept
/// nowhere; the provider's own words when it refuses; and what the page says depends on what the Host can do. Also the sections' names
/// and Folders and tools' toolchains.
/// </summary>
public sealed class ProvidersTests
{
    private const string Key = "  sk-test-0123456789abcdef \n";

    private static readonly string[] Pages = ["settings", "models", "secrets", "access", "workspaces", "appearance", "keyboard", "about"];

    [Fact]
    public async Task Ready_providers_come_first_and_a_planned_one_shows_as_coming_with_nothing_to_press()
    {
        var directory = new FakeDirectory(checks: true);
        var providers = new ProvidersViewModel(directory, new InlineUi());
        await providers.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["anthropic", "openai", "google"], providers.Rows.Select(static row => row.Id), StringComparer.Ordinal);
        ProviderRow google = providers.Rows[2];
        Assert.Equal(("Coming", false, true, "G"), (google.State, google.CanAdd, google.IsComing, google.Monogram));
        Assert.Equal(("Connected", "Fable 5.2, Opus 5.5", true), (providers.Rows[0].State, providers.Rows[0].ModelsLine, providers.Rows[0].HasModels));
        Assert.Equal(("Key not accepted", "Incorrect API key provided."), (providers.Rows[1].State, providers.Rows[1].Info.Problem));
        Assert.Equal("Paste your key. It's checked with OpenAI before saving, which costs nothing.", providers.Rows[1].Hint);
        Assert.Empty(providers.ListNote);

        providers.Open(google);
        Assert.False(google.IsOpen);
    }

    [Fact]
    public async Task A_key_is_sent_once_trimmed_and_kept_nowhere_and_the_row_then_shows_only_that_it_is_connected()
    {
        var directory = new FakeDirectory(checks: true);
        var providers = new ProvidersViewModel(directory, new InlineUi());
        await providers.LoadAsync(TestContext.Current.CancellationToken);
        ProviderRow openai = providers.Rows[1];
        int refreshes = 0;
        providers.RosterChanged += (_, _) => refreshes++;
        providers.Open(openai);

        Assert.True(await providers.SaveAsync(openai, Key, TestContext.Current.CancellationToken));

        Assert.Equal([("openai", "sk-test-0123456789abcdef")], directory.Sent);
        Assert.Equal(1, refreshes);
        Assert.True(await providers.SaveAsync(openai, Key, TestContext.Current.CancellationToken));
        Assert.Equal(2, refreshes);
        Assert.Equal((false, string.Empty, "Connected"), (openai.IsOpen, openai.Note, openai.State));
        Assert.DoesNotContain(providers.Rows, static row => row.AccessibleName.Contains("sk-test", StringComparison.Ordinal) || row.Note.Contains("sk-test", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_key_keeps_the_field_open_with_the_providers_own_words_and_a_short_one_is_not_sent()
    {
        var directory = new FakeDirectory(checks: true) { Refusal = "Incorrect API key provided." };
        var providers = new ProvidersViewModel(directory, new InlineUi());
        await providers.LoadAsync(TestContext.Current.CancellationToken);
        ProviderRow openai = providers.Rows[1];
        providers.Open(openai);

        Assert.False(await providers.SaveAsync(openai, "short", TestContext.Current.CancellationToken));
        Assert.Empty(directory.Sent);
        Assert.StartsWith("A key is at least 8 characters", openai.Note, StringComparison.Ordinal);

        Assert.False(await providers.SaveAsync(openai, Key, TestContext.Current.CancellationToken));
        Assert.Equal((true, "Not saved: Incorrect API key provided."), (openai.IsOpen, openai.Note));
    }

    [Fact]
    public async Task What_the_page_offers_follows_what_the_Host_can_do()
    {
        var providers = new ProvidersViewModel(new FakeDirectory(checks: false), new InlineUi());
        await providers.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Paste your key. The background service asks you to confirm once before it keeps it.", providers.Rows[1].Hint);
        Assert.Equal("This Host keeps a key for Anthropic only. The others are coming.", providers.ListNote);
        Assert.Equal(new ProviderAbilities(ListsProviders: false, ChecksKeys: false, AsksToKeep: true, Checks: false), new HostProviderDirectory(null!).Abilities);
        Assert.Equal(["openai", "google", "xai", "deepseek", "mistral", "openrouter"], HostProviderDirectory.Planned.Select(static planned => planned.Id), StringComparer.Ordinal);
    }

    [Fact]
    public void Each_page_name_leads_to_its_section_of_Settings()
    {
        Assert.Equal(
            ["General", "Models", "Models", "Access", "Folders and tools", "Appearance", "Keyboard", "About"],
            Pages.Select(static page => SettingsSection.Of(page)!.Label),
            StringComparer.Ordinal);
        Assert.Null(SettingsSection.Of("record"));
        Assert.Equal("settings.models", SettingsSection.Of("models")!.AutomationId);

        // The v13 boards' flat list: Local models is a page of its own; the older second-level names lead to the page that holds them.
        Assert.Equal("Local models", SettingsSection.Of("models.local")!.Label);
        Assert.Equal(("Models", "Local models", "Folders and tools"), (SettingsSection.Of("models.defaults")!.Label, SettingsSection.Of("models.backends")!.Label, SettingsSection.Of("workspaces.toolchains")!.Label));
        Assert.Equal(("Defaults", "Backends", "Toolchains", string.Empty), (SettingsSection.GroupOf("models.defaults"), SettingsSection.GroupOf("models.backends"), SettingsSection.GroupOf("workspaces.toolchains"), SettingsSection.GroupOf("about")));
    }

    [Fact]
    public void A_toolchain_says_whether_it_is_allowed_or_why_it_cannot_be_and_a_grant_not_found_is_listed_too()
    {
        var detected = new ToolchainDetectBody([new("dotnet", @"C:\Program Files\dotnet", ToolchainRoles.Programs, Granted: true), new("node", @"C:\Program Files\nodejs", ToolchainRoles.Programs, Granted: false), new("python", @"C:\Users\me\py", ToolchainRoles.Programs, Granted: false, Refusal: "It is inside your profile.")]);
        var listed = new ToolchainListBody([new(@"C:\Program Files\dotnet", ToolchainRoles.Programs, [], EntryAdded: false), new(@"D:\tools\Go", ToolchainRoles.Programs, [], EntryAdded: true)]);

        IReadOnlyList<ToolchainRow> rows = ToolchainRow.Of(detected, listed, canChange: true);

        Assert.Equal([".NET SDK", "Node.js", "Python", "Go"], rows.Select(static row => row.Title), StringComparer.Ordinal);
        Assert.Equal(["Remove", "Allow", string.Empty, "Remove"], rows.Select(static row => row.Action), StringComparer.Ordinal);
        Assert.Equal(("It is inside your profile.", false), (rows[2].Detail, rows[2].HasAction));
        Assert.Equal(["toolchains.remove.dotnet", "toolchains.allow.node", "toolchains.allow.python", "toolchains.remove.folder-go"], rows.Select(static row => row.ActionId), StringComparer.Ordinal);
    }

    /// <summary>The Host's coming provider methods, as a fake: two providers built, one planned, and the keys it was sent.</summary>
    private sealed class FakeDirectory(bool checks) : IProviderDirectory
    {
        private readonly HashSet<string> _connected = ["anthropic"];

        public List<(string Provider, string Key)> Sent { get; } = [];

        public string? Refusal { get; init; }

        public ProviderAbilities Abilities { get; } = new(ListsProviders: checks, ChecksKeys: checks, AsksToKeep: !checks, Checks: checks);

        public bool CanChange => true;

        public Task<IReadOnlyList<ProviderInfo>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ProviderInfo>>(
        [
            new("google", "Google", ProviderSupport.Planned, Connected: false, []),
            new("anthropic", "Anthropic", ProviderSupport.Ready, _connected.Contains("anthropic"), ["Fable 5.2", "Opus 5.5"], Tested: true),
            new("openai", "OpenAI", ProviderSupport.Ready, _connected.Contains("openai"), ["GPT 6.2 Sol"], Problem: _connected.Contains("openai") ? null : "Incorrect API key provided."),
        ]);

        public Task<ProviderAnswer> SetKeyAsync(string providerId, string key, CancellationToken cancellationToken)
        {
            Sent.Add((providerId, key));
            if (Refusal is { } refused)
            {
                return Task.FromResult(new ProviderAnswer(false, refused));
            }

            _connected.Add(providerId);
            return Task.FromResult(ProviderAnswer.Done);
        }

        public Task<ProviderAnswer> RemoveKeyAsync(string providerId, CancellationToken cancellationToken) => Task.FromResult(_connected.Remove(providerId) ? ProviderAnswer.Done : new ProviderAnswer(false, "No key is kept."));

        public Task<ProviderAnswer> CheckAsync(string providerId, CancellationToken cancellationToken) => Task.FromResult(ProviderAnswer.Done);
    }
}
