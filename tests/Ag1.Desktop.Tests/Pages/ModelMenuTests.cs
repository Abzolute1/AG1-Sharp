using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Pages;

/// <summary>
/// Settings → Models, fleshed out like Cursor's (2026-12-03), against a scripted Host: every model a session can use, grouped by provider,
/// found by its words; a switch for "show in the model menu" sent as <c>model.show</c> and shown as the Host answered; and the model menu
/// listing exactly the models switched on, and the one in use.
/// </summary>
public sealed class ModelMenuTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (ModelMenuViewModel Page, SampleSettingsCalls Host, HashSet<string> Hidden) Make(bool owner = true)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var host = new SampleSettingsCalls(owner);
        ModelListBody List() => BehaviourSamples.List("claude-sonnet-5-5") with { Models = [.. BehaviourSamples.Models.Select(model => model with { Shown = !hidden.Contains(model.Id) })] };
        host.On<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, _ => List())
            .On<ModelShowBody, ModelListBody>(UiMethods.ModelShow, body =>
            {
                _ = body.Shown ? hidden.Remove(body.Id) : hidden.Add(body.Id);
                return List();
            });
        return (new ModelMenuViewModel(host, new InlineUi()), host, hidden);
    }

    [Fact]
    public async Task Every_model_a_session_can_use_is_listed_by_provider_with_its_switch_as_the_Host_holds_it()
    {
        (ModelMenuViewModel page, _, _) = Make();

        await page.LoadAsync(Ct);

        Assert.True(page.IsReady);
        Assert.Equal(["Anthropic", "On this PC"], page.Groups.Select(static group => group.Provider), StringComparer.Ordinal);
        Assert.Equal(["Opus 5.5", "Sonnet 5.5", "Haiku 5.5"], page.Groups[0].Rows.Select(static row => row.Name), StringComparer.Ordinal);
        Assert.Equal(("anthropic", "local"), (page.Groups[0].ProviderId, page.Groups[1].ProviderId));
        Assert.All(page.Rows, static row => Assert.True(row.Shown));

        // A model whose provider has no key is not one a session can use: its provider is under "Add a provider" instead.
        Assert.DoesNotContain(page.Rows, static row => string.Equals(row.Id, "openai-gpt-5-5", StringComparison.Ordinal));
        Assert.Equal("Reasoning from Low to Max · 1,000,000 tokens of context", page.Rows[0].Line);
        Assert.Equal("Reasoning from Low to Max · 1,000,000 tokens of context · new sessions use it", page.Rows[1].Line);
        Assert.True(page.Rows[1].InUse);
    }

    [Fact]
    public async Task The_search_finds_models_by_name_provider_or_line_and_every_word_must_be_found()
    {
        (ModelMenuViewModel page, _, _) = Make();
        await page.LoadAsync(Ct);

        page.Query = "haiku";
        Assert.Equal(["Haiku 5.5"], page.Groups.SelectMany(static group => group.Rows).Select(static row => row.Name), StringComparer.Ordinal);

        page.Query = "anthropic  max";
        Assert.Equal(["Opus 5.5", "Sonnet 5.5"], page.Groups.SelectMany(static group => group.Rows).Select(static row => row.Name), StringComparer.Ordinal);

        page.Query = "qwen nothing";
        Assert.Empty(page.Groups);

        page.Query = string.Empty;
        Assert.Equal(4, page.Groups.Sum(static group => group.Rows.Count));
    }

    [Fact]
    public async Task A_switch_sends_model_show_and_the_page_shows_what_the_Host_answered()
    {
        (ModelMenuViewModel page, SampleSettingsCalls host, HashSet<string> hidden) = Make();
        await page.LoadAsync(Ct);
        ModelMenuRow haiku = page.Rows.Single(static row => string.Equals(row.Id, "claude-haiku-5-5", StringComparison.Ordinal));

        Assert.True(await page.ShowInMenuAsync(haiku, shown: false, Ct));

        Assert.Contains((UiMethods.ModelShow, (object)new ModelShowBody("claude-haiku-5-5", false)), host.Sent);
        Assert.Contains("claude-haiku-5-5", hidden);
        Assert.False(page.Rows.Single(static row => string.Equals(row.Id, "claude-haiku-5-5", StringComparison.Ordinal)).Shown);
        Assert.Equal("Haiku 5.5 is no longer in the model menu", page.Note);
        Assert.Equal(3, page.ShownCount);

        Assert.True(await page.ShowInMenuAsync(page.Rows.Single(static row => string.Equals(row.Id, "claude-haiku-5-5", StringComparison.Ordinal)), shown: true, Ct));
        Assert.Empty(hidden);
        Assert.Equal("Haiku 5.5 is in the model menu", page.Note);
    }

    [Fact]
    public async Task A_refused_switch_is_said_plainly_and_nothing_changes()
    {
        (ModelMenuViewModel page, SampleSettingsCalls host, _) = Make(owner: false);
        host.Refuse(UiMethods.ModelShow, "Only the owner's window can change the model menu.");
        await page.LoadAsync(Ct);

        Assert.False(await page.ShowInMenuAsync(page.Rows[0], shown: false, Ct));

        Assert.Equal("Only the owner's window can change the model menu.", page.Note);
        Assert.True(page.Rows[0].Shown);
        Assert.False(page.CanChange);
    }

    [Fact]
    public void The_model_menu_lists_exactly_the_models_switched_on_and_the_one_in_use()
    {
        ModelListBody listed = BehaviourSamples.List("claude-opus-5-5") with
        {
            Models = [.. BehaviourSamples.Models.Select(static model => model with { Shown = model.Id is "claude-sonnet-5-5" or "local" })],
        };

        ModelChoices choices = ModelChoices.Of(listed);

        Assert.Equal(["claude-opus-5-5", "claude-sonnet-5-5", "local"], choices.Main.Select(static choice => choice.Id), StringComparer.Ordinal);
        Assert.Empty(choices.More);
        Assert.DoesNotContain(choices.Main, static choice => string.Equals(choice.Id, "claude-haiku-5-5", StringComparison.Ordinal));
    }
}
