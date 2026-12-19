using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// "Start the local server with this model" (Models → Local models, D-P8-97) end to end: the model menu names the local choice by the
/// model the local server would start, from the same plan the start follows (<see cref="LocalLaunchPlans.FromHostAsync"/>, as the app
/// wires both), so the two never disagree: before any choice the first model that runs here, after a choice the one chosen, kept by the
/// Host. With a Host from before, which keeps no choice, the desktop's older choice of no model at all gives a plain "No local model
/// chosen" and a start that says why it starts nothing. A server that runs is named by what it serves. The library and the profiles are
/// test data.
/// </summary>
public sealed class LocalMenuAgreementTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_model_menu_names_the_local_model_the_server_would_start_and_both_follow_the_choice()
    {
        var host = new SampleSettingsCalls();
        LocalModelSamples.Install(host);
        DisplayPreferences preferences = DisplayPreferences.InMemory();
        var page = new LocalModelsViewModel(host, new InlineUi()) { Preferences = preferences };
        await page.LoadAsync(Ct);
        Func<CancellationToken, Task<LocalLaunchPlan?>> plans = cancellationToken => LocalLaunchPlans.FromHostAsync(host, preferences, cancellationToken);
        ModelListBody listed = Listed(served: null);

        Assert.Equal(("Qwen 3.6 35B-A3B", "Qwen 3.6 35B-A3B"), (await LocalName(listed, plans), (await plans(Ct))!.Model));

        Assert.True(await page.ChooseStartAsync(page.Models[1], Ct));
        LocalLaunchPlan chosen = (await plans(Ct))!;
        Assert.Equal(("Qwen 3.6 27B", "Qwen 3.6 27B"), (await LocalName(listed, plans), chosen.Model));
        Assert.Equal(page.Models[1].Name, chosen.Model);

        // A server that runs is named by what it serves, whatever the choice; a cloud model keeps its own name.
        ModelChoices running = await ModelChoices.OfAsync(Listed(served: "Llama 4 70B"), plans, Ct);
        Assert.Equal(["Llama 4 70B", "Opus 5.5"], running.Profiles.Select(static choice => choice.Name), StringComparer.Ordinal);
    }

    [Fact]
    public async Task Other_loopback_servers_keep_their_name_and_never_launch_the_library_server()
    {
        ModelListBody listed = Listed(served: null);
        var other = listed.Profiles[0] with { Id = "custom", Model = "local-test", Origin = "http://127.0.0.1:11434" };
        ModelChoices choices = await ModelChoices.OfAsync(listed with { Profiles = [other], InUse = "custom", Fixed = true },
            static _ => throw new InvalidOperationException("The library must not be consulted."), Ct);
        Assert.True(choices.FixedForNewChats);
        Assert.False(ModelChoices.Of(listed with { Fixed = true, SessionId = new Ag1.Domain.Ids.SessionId(1) }).FixedForNewChats);
        Assert.Equal("local-test", choices.Current!.Name);
        Assert.True(choices.Current.Local);
        Assert.False(choices.Current.ManagedLocal);
        var starter = new LocalModelStarter(static (_, _, _) => throw new InvalidOperationException(), static () => null);
        var launch = new LocalModelLaunch(starter, TimeProvider.System);
        Assert.True(await launch.EnsureAsync(choices.Current, Path.GetTempPath(), static _ => throw new InvalidOperationException(), Ct));
    }

    [Fact]
    public async Task With_an_older_Host_the_desktops_choice_of_no_local_model_is_said_and_starts_nothing()
    {
        var host = new SampleSettingsCalls();
        LocalModelSamples.Install(host);
        _ = host.On<EmptyBody, LocalModelListBody>(LocalMethods.ModelList, _ => new LocalModelListBody(LocalModelSamples.Models, [], @"C:\models", LocalModelSamples.Machine));
        DisplayPreferences preferences = DisplayPreferences.InMemory();
        preferences.LocalMenu = [];
        Func<CancellationToken, Task<LocalLaunchPlan?>> plans = cancellationToken => LocalLaunchPlans.FromHostAsync(host, preferences, cancellationToken);
        var starter = new LocalModelStarter(static (_, _, _) => null, static () => null) { Planned = plans };

        Assert.Equal(ModelChoices.NoLocalChosen, await LocalName(Listed(served: null), plans));
        string? why = await starter.EnsureAsync(Path.GetTempPath(), static _ => Task.FromResult(false), TimeProvider.System, Ct);
        Assert.Equal(LocalLaunchPlans.NoneChosen, why);
    }

    private static async Task<string> LocalName(ModelListBody listed, Func<CancellationToken, Task<LocalLaunchPlan?>> plans) =>
        (await ModelChoices.OfAsync(listed, plans, Ct)).Profiles.Single(static choice => choice.Local).Name;

    private static ModelListBody Listed(string? served) => new(
        [
            new ModelProfileBody("local", ModelProtocols.OpenAiCompat, "qwen3.6-35b-a3b", 90_000, 8_192, Local: true, "http://127.0.0.1:8080", NeedsKey: false, 120_000, 60_000, Served: served),
            new ModelProfileBody("opus", ModelProtocols.Anthropic, "claude-opus-5-5", 200_000, 64_000, Local: false, "https://api.anthropic.com:443", NeedsKey: true, 120_000, 60_000),
        ],
        InUse: "local",
        Default: "local");
}
