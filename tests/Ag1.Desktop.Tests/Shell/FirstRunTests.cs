using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The first screen (2026-12-03), from <c>host.status {setup: true}</c>: no model at all shows the two choices, a model leads to the
/// start, and an older Host that does not say changes nothing. The Host's answers are test data.
/// </summary>
public sealed class FirstRunTests
{
    [Fact]
    public void No_model_at_all_shows_the_two_choices_only_when_there_is_no_session_yet()
    {
        var none = new HostSetupBody(ModelReady: false, ModelsAvailable: 0, [], [], FolderGranted: false);
        Assert.Equal(FirstRunStep.Choices, FirstRun.Of(none, sessions: 0));
        Assert.Equal(FirstRunStep.Nothing, FirstRun.Of(none, sessions: 3));
    }

    [Fact]
    public void A_model_leads_to_the_start_with_sessions_or_without()
    {
        var ready = new HostSetupBody(ModelReady: true, ModelsAvailable: 2, ["anthropic"], [], FolderGranted: true, "sonnet");
        Assert.Equal(FirstRunStep.Start, FirstRun.Of(ready, sessions: 0));
        Assert.Equal(FirstRunStep.Start, FirstRun.Of(ready, sessions: 1));

        // A model a session could use, though no default is chosen yet, is not "no model at all".
        Assert.Equal(FirstRunStep.Start, FirstRun.Of(ready with { ModelReady = false, ModelsAvailable = 1 }, sessions: 0));
        Assert.Equal(FirstRunStep.Nothing, FirstRun.Of(null, sessions: 0));
    }

    [Fact]
    public async Task The_setup_is_asked_for_in_one_call_and_a_Host_that_refuses_says_nothing()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script
            .Answer(UiMethods.HostStatus, new HostStatusBody("scripted", 1, IpcProtocol.OwnerRole, 1, 1, 0, Offline: true, Setup: new HostSetupBody(false, 0, [], ["llama-server"], false))));

        HostSetupBody? setup = await FirstRun.SetupAsync(host.Connection, TestContext.Current.CancellationToken);

        Assert.Equal(["llama-server"], setup!.LocalServers);
        Assert.True(host.Bodies<HostStatusRequestBody>(UiMethods.HostStatus)[^1].Setup);

        await using ScriptedConnection older = await ScriptedConnection.OpenAsync(static _ => { });
        Assert.Null(await FirstRun.SetupAsync(older.Connection, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_choices_lead_to_a_Settings_page_that_exists()
    {
        Assert.NotNull(Ag1.Desktop.Presentation.Pages.SettingsSection.Of(FirstRun.PageOf("providers", "models")));
        Assert.NotNull(Ag1.Desktop.Presentation.Pages.SettingsSection.Of(FirstRun.PageOf("local-models", "no-such-page")));
    }
}
