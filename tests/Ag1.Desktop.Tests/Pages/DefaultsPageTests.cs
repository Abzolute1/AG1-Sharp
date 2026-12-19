using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Models → Defaults against a scripted Host: the models a new session can start with, each with its provider, where it runs and its
/// reasoning levels; a choice saved at once with a quiet word; the level new sessions start at; none chosen, a fixed model, an empty list,
/// a refusal and a window that is not the owner's, each said plainly.
/// </summary>
public sealed class DefaultsPageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (DefaultsViewModel Page, SampleSettingsCalls Host) Make(bool owner = true)
    {
        var host = new SampleSettingsCalls(owner);
        BehaviourSamples.Install(host);
        return (new DefaultsViewModel(host, new InlineUi()), host);
    }

    [Fact]
    public async Task The_page_lists_the_models_a_session_can_use_each_in_plain_words_with_the_one_new_sessions_start_with()
    {
        (DefaultsViewModel page, _) = Make();
        Assert.True(page.IsLoading);

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal(["Opus 5.5", "Sonnet 5.5", "Haiku 5.5", "Qwen 3.6 35B-A3B"], page.Models.Select(static row => row.Name), StringComparer.Ordinal);
        Assert.Equal("Anthropic · in the cloud · reasoning from Low to Max", page.Models[0].Line);
        Assert.Equal("Anthropic · in the cloud · reasoning from Low to High", page.Models[2].Line);
        Assert.Equal("Runs on this PC", page.Models[3].Line);
        Assert.Equal(["claude-sonnet-5-5"], page.Models.Where(static row => row.IsChosen).Select(static row => row.Id), StringComparer.Ordinal);
        Assert.Equal(("High", "Low, Medium, High, Extra high and Max"), (page.Reasoning, page.Levels));
        Assert.False(page.HasNone);
        Assert.Null(page.Locked);
        Assert.DoesNotContain(page.Models, static row => string.Equals(row.Id, "openai-gpt-5-5", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Choosing_a_model_sends_model_set_for_new_sessions_and_says_so_quietly()
    {
        (DefaultsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);

        Assert.True(await page.ChooseAsync(page.Models[3], Ct));

        Assert.Contains((UiMethods.ModelSet, (object)new ModelSetBody("local")), host.Sent);
        Assert.Equal(["local"], page.Models.Where(static row => row.IsChosen).Select(static row => row.Id), StringComparer.Ordinal);
        Assert.Equal("Saved. New sessions start with Qwen 3.6 35B-A3B.", page.Note);
        Assert.False(page.HasReasoning);

        int sent = host.Sent.Count;
        Assert.True(await page.ChooseAsync(page.Models[3], Ct));
        Assert.Equal(sent, host.Sent.Count);
    }

    [Fact]
    public async Task A_refused_choice_keeps_what_the_Host_holds_and_says_why()
    {
        (DefaultsViewModel page, SampleSettingsCalls host) = Make();
        await page.LoadAsync(Ct);
        _ = host.Refuse(UiMethods.ModelSet, "The list of models could not be saved: the disk is full");

        Assert.False(await page.ChooseAsync(page.Models[0], Ct));

        Assert.Equal("The list of models could not be saved: the disk is full.", page.Note);
        Assert.Equal(["claude-sonnet-5-5"], page.Models.Where(static row => row.IsChosen).Select(static row => row.Id), StringComparer.Ordinal);
    }

    [Fact]
    public async Task No_model_chosen_a_fixed_model_and_an_empty_list_are_said_plainly()
    {
        var host = new SampleSettingsCalls();
        BehaviourSamples.Install(host);
        _ = host.On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => BehaviourSamples.List(null));
        var none = new DefaultsViewModel(host, new InlineUi());
        await none.LoadAsync(Ct);
        Assert.True(none.HasNone);
        Assert.False(none.HasReasoning);
        Assert.Equal("Choose a default model for new chats. Existing chats keep their current model.", DefaultsViewModel.NoneText);

        _ = host.On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => BehaviourSamples.List("claude-opus-5-5") with { Fixed = true });
        var fixedModel = new DefaultsViewModel(host, new InlineUi());
        await fixedModel.LoadAsync(Ct);
        Assert.False(fixedModel.CanChoose);
        Assert.StartsWith("The background service was started with a fixed model", fixedModel.Locked, StringComparison.Ordinal);
        Assert.False(await fixedModel.ChooseAsync(fixedModel.Models[1], Ct));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.ModelSet, StringComparison.Ordinal));

        _ = host.On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => new ModelListBody([], Models: [BehaviourSamples.Models[4]]));
        var empty = new DefaultsViewModel(host, new InlineUi());
        await empty.LoadAsync(Ct);
        Assert.True(empty.IsEmpty);

        _ = host.Refuse(UiMethods.ModelList, "The background service is shutting down");
        var failed = new DefaultsViewModel(host, new InlineUi());
        await failed.LoadAsync(Ct);
        Assert.Equal((true, "The background service is shutting down."), (failed.IsFailed, failed.Problem));
    }

    [Fact]
    public async Task A_window_that_is_not_the_owners_shows_the_models_and_says_why_it_cannot_choose()
    {
        (DefaultsViewModel page, SampleSettingsCalls host) = Make(owner: false);
        await page.LoadAsync(Ct);

        Assert.Equal(4, page.Models.Count);
        Assert.False(page.CanChoose);
        Assert.Equal(BehaviourWords.NotOwner, page.Locked);
        Assert.False(await page.ChooseAsync(page.Models[0], Ct));
        Assert.DoesNotContain(host.Sent, static sent => string.Equals(sent.Method, UiMethods.ModelSet, StringComparison.Ordinal));
    }
}
