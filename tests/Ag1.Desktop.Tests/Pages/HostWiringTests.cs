using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// What the Host gained on 2026-12-03, as Settings uses it, against the scripted Host of each page: the reasoning level per model and
/// Ultra for new sessions (<c>session.settings</c> with no session, following <c>session.settings.changed</c>); a model's working-memory
/// line in the Host's words (<c>Reason</c>); MCP servers that follow <c>mcp.changed</c>, are tested before they are saved
/// (<c>Candidate</c>) and have their tools approved in the app (<c>mcp.tool.approve</c>); and a finished download said in the Host's
/// words (<c>Reason</c>) with what it made (<c>Result</c>) opened at once. All of it is test data.
/// </summary>
public sealed class HostWiringTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Defaults_sets_the_level_new_sessions_of_each_model_start_at_and_Ultra_for_new_sessions_and_follows_the_Hosts_changes()
    {
        var host = new SampleSettingsCalls();
        BehaviourSamples.Install(host);
        var page = new DefaultsViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);

        // Opus starts at Extra high, the others at their own; the model on this PC has no levels to choose.
        Assert.Equal(["claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5"], page.Leveled.Select(static row => row.Id), StringComparer.Ordinal);
        DefaultModelRow opus = page.Leveled[0], sonnet = page.Leveled[1];
        Assert.Equal((4, "New sessions start at Extra high."), (opus.LevelIndex, opus.LevelLine));
        Assert.Equal((0, "New sessions start at the model's own level, High."), (sonnet.LevelIndex, sonnet.LevelLine));
        Assert.Equal(["The model's own, High", "Low", "Medium", "High", "Extra high", "Max"], sonnet.LevelChoices, StringComparer.Ordinal);
        Assert.Equal((true, false), (page.HasUltra, page.DefaultUltra));
        Assert.StartsWith("New sessions of Opus 5.5 and Sonnet 5.5 start with Ultra on", page.UltraLine, StringComparison.Ordinal);

        Assert.True(await page.SetLevelAsync(sonnet, 2, Ct));
        SessionSettingsSetBody sent = (SessionSettingsSetBody)host.Sent[^1].Body;
        Assert.Equal((null, "medium"), (sent.SessionId, sent.Levels!["claude-sonnet-5-5"]));
        Assert.Equal(("medium", "Saved. New sessions of Sonnet 5.5 start at Medium."), (sonnet.Level, page.Note));
        Assert.True(await page.SetLevelAsync(opus, 0, Ct));
        Assert.Null(((SessionSettingsSetBody)host.Sent[^1].Body).Levels!["claude-opus-5-5"]);
        Assert.Null(opus.Level);
        Assert.True(await page.SetUltraAsync(on: true, Ct));
        Assert.Equal((true, true), (((SessionSettingsSetBody)host.Sent[^1].Body).Ultra, page.DefaultUltra));

        // Another window changed them: the page follows; a session's own change is not this page's.
        page.OnEvent(Changed(new SessionSettingsBody(4, 4, DefaultUltra: null, Levels: new Dictionary<string, string>(StringComparer.Ordinal) { ["claude-haiku-5-5"] = "low" })));
        page.OnEvent(Changed(new SessionSettingsBody(4, 4, Ag1.Domain.Ids.SessionId.Parse("ses_00000000000000000000000000000009"), Ultra: true)));
        Assert.Equal((false, null, null, "low"), (page.DefaultUltra, opus.Level, sonnet.Level, page.Leveled[2].Level));

        // With no model that offers Ultra, there is no switch.
        _ = host.On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => BehaviourSamples.List("claude-haiku-5-5") with { Models = [.. BehaviourSamples.Models.Select(static model => model with { Ultra = null })] });
        var plain = new DefaultsViewModel(host, new InlineUi());
        await plain.LoadAsync(Ct);
        Assert.False(plain.HasUltra);
    }

    [Fact]
    public async Task A_models_working_memory_line_is_the_Hosts_reason_read_again_after_a_change()
    {
        var host = new SampleSettingsCalls();
        BehaviourSamples.Install(host);
        var page = new MemoryViewModel(host, new InlineUi());
        await page.LoadAsync(Ct);
        MemoryRow sonnet = page.Models[1];
        Assert.Equal("Starts at 120K for this model and adjusts as each session shows what it needs.", sonnet.Trade);

        Assert.True(await page.ChooseAsync(sonnet, MemoryWords.Lean, Ct));

        // The Host gives no reason for a model it has no session of under Lean: the line says the choice's trade.
        Assert.Equal((ContextMethods.ModeRead, (object)new ContextModeReadBody("claude-sonnet-5-5")), host.Sent[^1]);
        Assert.Equal((MemoryWords.Lean, (string?)null, MemoryWords.Trade(MemoryWords.Lean, null)), (sonnet.Mode, sonnet.Reason, sonnet.Trade));
    }

    [Fact]
    public async Task MCP_servers_follow_mcp_changed_are_tested_before_saving_and_have_their_tools_approved_in_the_app()
    {
        var host = new SampleSettingsCalls();
        ConnectionSamples.Install(host);
        var ui = new InlineUi();
        var page = new McpServersViewModel(host, ui);
        await page.LoadAsync(Ct);

        // A change made elsewhere: the list is read again, not on a timer.
        int reads = host.Sent.Count(static sent => string.Equals(sent.Method, UiMethods.McpList, StringComparison.Ordinal));
        _ = host.On<EmptyBody, McpListBody>(UiMethods.McpList, _ => new McpListBody([McpSamples.Notes]));
        var followed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Servers.CollectionChanged += (_, _) =>
        {
            if (page.Servers.Count == 1 && page.TurnedOff.Count == 0)
            {
                followed.TrySetResult();
            }
        };
        page.OnEvent(new Envelope(EnvelopeKind.Event, 0, UiMethods.McpChanged, IpcBody.Encode(new McpChangedBody("team-wiki", McpChanges.Removed))));
        await followed.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.Equal(reads + 1, host.Sent.Count(static sent => string.Equals(sent.Method, UiMethods.McpList, StringComparison.Ordinal)));
        ConnectionSamples.Install(host);
        await page.LoadAsync(Ct);

        // Tested before it is added: the candidate goes on mcp.test, nothing is added, and a server with a key waits to be added.
        page.ToggleForm();
        (page.Form.IsProgram, page.Form.Address, page.Form.Name) = (false, "https://mcp.example.com/mcp", "docs");
        await page.TestFormAsync([], Ct);
        McpTestBody tested = (McpTestBody)host.Sent[^1].Body;
        Assert.Equal(("docs", "https://mcp.example.com/mcp", (Ag1.Domain.Ids.WorkspaceId?)null), (tested.Server, tested.Candidate!.Http!.Endpoint, tested.WorkspaceId));
        Assert.Equal("Worked. It started in 0.62s and listed 2 tools in 0.14s.", page.Form.TestWords);
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.McpAdd, StringComparison.Ordinal));
        page.Form.Name = "docs2";
        Assert.Empty(page.Form.TestWords);
        McpSecretField key = page.Form.AddSecret();
        key.Name = "Authorization";
        int sent = host.Sent.Count;
        await page.TestFormAsync([string.Empty], Ct);
        Assert.Equal((sent, "A server with a key is tested once it is added: adding it asks you where the key may go."), (host.Sent.Count, page.Form.Problem));

        // A tool waiting for approval is approved here: mcp.tool.approve, for the program's folder, and the list shows it approved.
        McpServerRow notes = page.Servers[0];
        McpToolLine waiting = Assert.Single(notes.Tools, static tool => tool.Approvable);
        Assert.True(await page.ApproveAsync(notes, waiting, Ct));
        McpToolApproveBody approved = (McpToolApproveBody)host.Sent.Last(static sent => string.Equals(sent.Method, UiMethods.McpToolApprove, StringComparison.Ordinal)).Body;
        Assert.Equal(("notes", "append_note", FolderSamples.Folders[0].WorkspaceId, (string?)null), (approved.Server, approved.Tool, approved.WorkspaceId, approved.Permission));
        Assert.All(page.Servers[0].Tools, static tool => Assert.True(tool.Ready));
        Assert.Equal("append_note is approved. The agent may use it, and asks you each time.", page.Note);
    }

    [Fact]
    public async Task A_finished_download_is_said_in_the_Hosts_words_and_what_it_made_is_opened_at_once()
    {
        var host = new SampleSettingsCalls();
        LocalModelSamples.Install(host);
        BackendSamples.Install(host);
        var backends = new BackendsViewModel(host, new InlineUi());
        await backends.LoadAsync(Ct);

        backends.Follow(BackendSamples.Downloading with { Stage = DownloadStages.Ready, Reason = "my tuned build is ready.", Result = "tuned" });

        Assert.Equal("my tuned build is ready.", backends.Note);
        Assert.Equal(["tuned"], backends.Backends.Where(static row => row.IsOpen).Select(static row => row.Id), StringComparer.Ordinal);

        DisplayPreferences preferences = DisplayPreferences.InMemory();
        var models = new LocalModelsViewModel(host, new InlineUi()) { Preferences = preferences };
        await models.LoadAsync(Ct);
        Assert.True(await models.ChooseStartAsync(models.Models[1], Ct));
        string file = models.Models[2].Body.Path;
        models.Follow(LocalModelSamples.Downloading with { Id = "dl-new", Stage = DownloadStages.Downloading });
        models.Follow(LocalModelSamples.Downloading with { Id = "dl-new", Stage = DownloadStages.Ready, Reason = "Llama 4 70B is in the library: " + file + ".", Result = file });

        Assert.Equal("Llama 4 70B is in the library: " + file + ".", models.Note);
        Assert.Equal(["llama4-70b"], models.Models.Where(static row => row.IsOpen).Select(static row => row.Id), StringComparer.Ordinal);

        // The model chosen to start the local server stays the one chosen; nothing is kept on the desktop's side.
        Assert.Equal([false, true, false], models.Models.Select(static row => row.Starts));
        Assert.Null(preferences.LocalMenu);
    }

    private static Envelope Changed(SessionSettingsBody body) => new(EnvelopeKind.Event, 0, AgentMethods.Changed, IpcBody.Encode(body));
}
