using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;
using static Ag1.Desktop.Tests.Pages.LocalModelPageSetup;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>Planning, changing and migrating the model chosen to start the local server.</summary>
public sealed class LocalServerSelectionTests
{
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
        _ = host.Refuse(LocalMethods.ModelList, "Disconnected");
        var refused = await LocalLaunchPlans.FromHostAsync(host, preferences: null, Ct);
        Assert.NotNull(refused);
        Assert.Null(refused.Executable);
        Assert.Contains("Reconnect", refused.Why, StringComparison.Ordinal);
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
}
