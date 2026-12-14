using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Models → Agents against a scripted Host: how many agents may work at the same time in a new session, saved at once for new sessions
/// only; Ultra in one line, named only for the models whose information offers it, and said plainly when none does.
/// </summary>
public sealed class AgentsPageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (AgentsViewModel Page, SampleSettingsCalls Host) Make(bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        BehaviourSamples.Install(host);
        return (new AgentsViewModel(host, new InlineUi()), host);
    }

    [Fact]
    public async Task The_limit_of_new_sessions_is_read_and_saved_at_once_with_a_quiet_word()
    {
        (AgentsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        Assert.True(page.IsReady);
        Assert.Contains((AgentMethods.Read, (object)new SessionSettingsReadBody()), host.Sent);
        Assert.Equal((4, "up to 4 agents at the same time"), (page.Agents, page.LimitWords));
        Assert.Equal(Enumerable.Range(1, 16), AgentsViewModel.Limits);

        Assert.True(await page.SetAgentsAsync(8, Ct));
        Assert.Contains((AgentMethods.Set, (object)new SessionSettingsSetBody(Agents: 8)), host.Sent);
        Assert.Equal((8, "Saved. New sessions run up to 8 agents at the same time."), (page.Agents, page.Note));

        Assert.True(await page.SetAgentsAsync(1, Ct));
        Assert.Equal("Saved. New sessions run one agent at a time.", page.Note);

        _ = host.Refuse(AgentMethods.Set, "Give the agents limit of new sessions, 1 to 16");
        Assert.False(await page.SetAgentsAsync(17, Ct));
        Assert.Equal((1, "Give the agents limit of new sessions, 1 to 16."), (page.Agents, page.Note));
    }

    [Fact]
    public async Task A_change_from_elsewhere_is_followed()
    {
        (AgentsViewModel page, _) = Make();
        await page.LoadAsync(Ct);

        page.OnEvent(new Envelope(EnvelopeKind.Event, 0, AgentMethods.Changed, IpcBody.Encode(new SessionSettingsBody(12, 12))));

        Assert.Equal(12, page.Agents);
    }

    [Fact]
    public async Task Ultra_is_named_only_for_the_models_that_offer_it_and_said_plainly_when_none_does()
    {
        (AgentsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        Assert.Equal("Several agents plan, build and check the work. Uses more of your model.", AgentsViewModel.UltraLine);
        Assert.True(page.HasUltra);
        Assert.Equal(["Opus 5.5", "Sonnet 5.5"], page.UltraModels, StringComparer.Ordinal);
        Assert.Equal("Offered for Opus 5.5 and Sonnet 5.5. Turn it on for one session in the model menu, or for new sessions in Defaults.", page.UltraWords);

        _ = host.On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => BehaviourSamples.List("local") with { Models = [.. BehaviourSamples.Models.Where(static model => model.Ultra != true || !model.Available)] });
        var later = new AgentsViewModel(host, new InlineUi());
        await later.LoadAsync(Ct);
        Assert.False(later.HasUltra);
        Assert.Equal("None of the models you can use now offers Ultra. GPT-5.5 offers it once its provider's key is added in Providers.", later.UltraWords);

        _ = host.On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => BehaviourSamples.List("local") with { Models = [BehaviourSamples.Models[3]] });
        var none = new AgentsViewModel(host, new InlineUi());
        await none.LoadAsync(Ct);
        Assert.Equal("None of your models offers Ultra. It needs a cloud model that uses tools and has the extra high reasoning level.", none.UltraWords);
    }

    [Fact]
    public async Task A_refused_read_says_why_and_a_window_that_is_not_the_owners_sends_nothing()
    {
        var host = new SampleSettingsCalls();
        BehaviourSamples.Install(host);
        _ = host.Refuse(AgentMethods.Read, "The background service is shutting down");
        var failed = new AgentsViewModel(host, new InlineUi());
        await failed.LoadAsync(Ct);
        Assert.Equal((true, "The background service is shutting down."), (failed.IsFailed, failed.Problem));

        (AgentsViewModel page, SampleSettingsCalls watched) = Make(owner: false);
        await page.LoadAsync(Ct);
        Assert.False(await page.SetAgentsAsync(2, Ct));
        Assert.DoesNotContain(watched.Sent, static sent => string.Equals(sent.Method, AgentMethods.Set, StringComparison.Ordinal));
    }
}
