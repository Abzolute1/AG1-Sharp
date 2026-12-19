using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// What the model and access pickers under the composer offer (audit P1, P11; v11, stage C): each profile by its model's name with
/// a muted word of where it runs, the session's own marked, the effort only where the provider takes one, and the store's problem in
/// the Host's words; the access levels in the settled wording, without Bypass permissions. The profiles are test data.
/// </summary>
public sealed class ModelChoicesTests
{
    [Theory]
    [InlineData("qwen4-35b-a3b-custom-ag1-fa409085", "Qwen 4 35B A3B custom")]
    [InlineData("custom-model-ag1-014a0e", "custom-model")]
    [InlineData("local-ag1-preview", "local-ag1-preview")]
    [InlineData("name-ag1-55", "name-ag1-55")]
    [InlineData("model-ag1-abcdef-v2", "model-ag1-abcdef-v2")]
    public void Only_local_generated_identifiers_are_shortened_in_the_composer(string name, string display)
    {
        var local = new ModelChoice("id", name, "On this PC", true, false) { Local = true };
        Assert.Equal(display, local.ComposerName, StringComparer.Ordinal);
        Assert.Equal(name, local.Name, StringComparer.Ordinal);
        Assert.Equal(name, (local with { Local = false }).ComposerName, StringComparer.Ordinal);
        Assert.Contains(name, local.AccessibleName, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_profile_says_its_model_and_where_it_runs_and_the_sessions_own_is_marked()
    {
        var listed = new ModelListBody(
            [
                Profile("local", ModelProtocols.OpenAiCompat, "local", local: true, served: "Qwen 3.6 35B-A3B"),
                Profile("lan", ModelProtocols.OpenAiCompat, "qwen-27b", origin: "http://192.168.1.20:8080", isPrivate: true),
                Profile("anthropic", ModelProtocols.Anthropic, "claude-opus", origin: "https://api.anthropic.com"),
                Profile("router", ModelProtocols.OpenAiCompat, "gpt-x", origin: "https://api.example.com"),
            ],
            InUse: "local",
            Effort: "high");

        ModelChoices choices = ModelChoices.Of(listed);

        Assert.Equal(["Qwen 3.6 35B-A3B", "qwen-27b", "claude-opus", "gpt-x"], choices.Profiles.Select(static choice => choice.Name), StringComparer.Ordinal);
        Assert.Equal(["On this PC", "Your network", "Anthropic", "api.example.com"], choices.Profiles.Select(static choice => choice.Detail), StringComparer.Ordinal);
        Assert.Equal([true, false, false, false], choices.Profiles.Select(static choice => choice.InUse));
        Assert.Equal(("Qwen 3.6 35B-A3B", false, "composer.model.local"), (choices.Label, choices.OffersEffort, choices.Profiles[0].AutomationId));
        Assert.Equal("Qwen 3.6 35B-A3B, On this PC, in use", choices.Profiles[0].AccessibleName);
        Assert.Null(choices.Problem);
    }

    [Fact]
    public void The_effort_is_offered_only_where_the_provider_takes_one_and_the_stores_problem_is_said()
    {
        ModelChoices anthropic = ModelChoices.Of(new ModelListBody([Profile("anthropic", ModelProtocols.Anthropic, "claude-opus")], InUse: "anthropic", Effort: "xhigh", Problem: "providers.json: line 3 is not JSON."));

        Assert.True(anthropic.OffersEffort);
        Assert.Equal("Extra high", anthropic.EffortLabel);
        Assert.Equal(["low", "medium", "high", "xhigh", "max"], ModelChoices.Efforts.Select(static effort => effort.Key), StringComparer.Ordinal);
        Assert.Equal("providers.json: line 3 is not JSON.", anthropic.Problem);
        Assert.Equal(("No model", false), (ModelChoices.Of(new ModelListBody([Profile("anthropic", ModelProtocols.Anthropic, "claude-opus")])).Label, ModelChoices.None.OffersEffort));
    }

    [Fact]
    public void The_access_picker_offers_the_Hosts_modes_in_honest_words_and_never_bypass_permissions()
    {
        // v11, stage D: what each level does, in one muted line; nothing is called "Bypass permissions", which no mode of the Host is.
        Assert.Equal(["Read only", "Ask for permission", "Act without asking", "Plan", "Goal"], AccessLevel.Offered.Select(static level => level.Label), StringComparer.Ordinal);
        Assert.Equal(
            ["Reads and searches, changes nothing", "Asks before edits, commands and the web", "Edits and runs commands; asks for new sites", "Nothing changes until you approve a plan", "Keeps working until it is done or its budget runs out"],
            AccessLevel.Offered.Select(static level => level.Description),
            StringComparer.Ordinal);
        Assert.DoesNotContain(AccessLevel.All, static level => level.Label.Contains("Bypass", StringComparison.Ordinal));
    }

    [Fact]
    public void A_model_shows_exactly_the_levels_it_supports_and_its_name_in_words()
    {
        ModelChoices anthropic = ModelChoices.Of(new ModelListBody([Profile("anthropic", ModelProtocols.Anthropic, "claude-sonnet-5-5")], InUse: "anthropic", Effort: "high"));
        ModelChoices local = ModelChoices.Of(new ModelListBody([Profile("local", ModelProtocols.OpenAiCompat, "local", local: true, served: "Qwen 3.6 35B-A3B")], InUse: "local", Effort: "high"));

        Assert.Equal(("Sonnet 5.5", "High", 2), (anthropic.Label, anthropic.EffortLabel, anthropic.EffortIndex));
        Assert.Equal(["Low", "Medium", "High", "Extra high", "Max"], anthropic.Reasoning.Levels.Select(static level => level.Label), StringComparer.Ordinal);
        Assert.Equal((false, string.Empty, ReasoningKind.None), (local.OffersEffort, local.EffortLabel, local.Reasoning.Kind));
        Assert.True(local.Current!.Local);

        // A model of three levels has three stops, and an unknown effort falls back to the model's default, else the last.
        var three = new ReasoningLevels(ReasoningKind.Levels, [new("low", "Low"), new("medium", "Medium"), new("high", "High")], "medium");
        Assert.Equal((1, 2, 0), (three.IndexOf("nonsense"), three.IndexOf("high"), three.IndexOf("low")));
        Assert.Equal(2, (three with { Default = null }).IndexOf(null));
        Assert.Equal(("Extra high", "Off", "Turbo"), (ReasoningLevels.LabelOf("xhigh"), ReasoningLevels.LabelOf("none"), ReasoningLevels.LabelOf("turbo")));
        Assert.Equal(("claude-opus", "Opus 5.5", "gpt-6.2-sol"), (ModelChoice.NameOf("claude-opus"), ModelChoice.NameOf("claude-opus-5-5"), ModelChoice.NameOf("gpt-6.2-sol")));
    }

    [Fact]
    public void The_menu_lists_nine_models_at_most_the_one_in_use_always_and_the_rest_under_More_grouped_by_provider()
    {
        ModelProfileBody[] profiles =
        [
            .. Enumerable.Range(1, 10).Select(static index => Profile("p" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), ModelProtocols.OpenAiCompat, "m" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), origin: index % 2 == 0 ? "https://a.example" : "https://b.example")),
            Profile("anthropic", ModelProtocols.Anthropic, "claude-opus-5-5"),
        ];
        ModelChoices choices = ModelChoices.Of(new ModelListBody(profiles, InUse: "anthropic", Effort: "max"));

        Assert.Equal(9, choices.Main.Count);
        Assert.Contains(choices.Main, static choice => choice.InUse);
        Assert.Equal(["p9", "p10"], choices.More.SelectMany(static group => group.Models).Select(static choice => choice.Id), StringComparer.Ordinal);
        Assert.Equal(["b.example", "a.example"], choices.More.Select(static group => group.Provider), StringComparer.Ordinal);
        Assert.Empty(ModelChoices.Of(new ModelListBody([Profile("anthropic", ModelProtocols.Anthropic, "claude-opus-5-5")], InUse: "anthropic")).More);
    }

    private static ModelProfileBody Profile(string id, string protocol, string model, bool local = false, string origin = "http://127.0.0.1:8080", bool isPrivate = false, string? served = null) =>
        new(id, protocol, model, 200_000, 32_000, local, origin, NeedsKey: string.Equals(protocol, ModelProtocols.Anthropic, StringComparison.Ordinal), 60_000, 60_000, Served: served, Private: isPrivate ? true : null);
}
