using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Goals;
using Ag1.Kernel.Goals;

namespace Ag1.Desktop.Tests.Goals;

/// <summary>
/// The composer's Goal options (plan revision 165, row D-P8-87): Standard is the Host's defaults, every preset starts a goal, No limit
/// joins them and an empty number has no limit (row D-P8-115), what is chosen is kept for each folder across a restart, a folder never
/// chosen for shows the Host's rule for the model, and a choice that would not start says why in one line.
/// </summary>
public sealed class GoalChoiceTests
{
    private static GoalBudgetBody Body(Ag1.Contracts.Events.GoalBudgets budgets) => new(budgets.Tokens, budgets.WallClockMs, budgets.ToolCalls, budgets.ModelRequests);

    [Fact]
    public void The_presets_are_the_Hosts_defaults_a_working_day_a_night_and_no_limit_each_of_which_starts_a_goal()
    {
        Assert.Equal(Body(GoalSpec.DefaultBudgets), GoalPreset.Defaults);
        Assert.Equal(new GoalBudgetBody(), GoalPreset.NoLimit.Budgets);
        Assert.Equal(GoalPreset.Defaults, GoalPreset.Standard.Budgets);
        Assert.Equal(new GoalBudgetBody(6_000_000, 36_000_000, 1_500, 900), GoalPreset.LongRun.Budgets);
        Assert.Equal(new GoalBudgetBody(20_000_000, 57_600_000, 5_000, 3_000), GoalPreset.Overnight.Budgets);
        Assert.Equal(["standard", "long", "overnight", "unlimited"], GoalPreset.Offered.Select(static preset => preset.Key), StringComparer.Ordinal);
        Assert.All(GoalPreset.Offered, static preset =>
        {
            Assert.Null(GoalNumbers.Problem(preset.Budgets));
            GoalBudgetBody budgets = preset.Budgets;
            new GoalSpec("x", [], Ag1.Contracts.Events.GoalMode.Direct, Budgets: new(budgets.Tokens ?? long.MaxValue, budgets.WallClockMs ?? long.MaxValue, budgets.ToolCalls ?? int.MaxValue, budgets.ModelRequests ?? int.MaxValue)).Validate();
        });
        Assert.Equal("Runs until it is done, paused or cancelled", GoalPreset.NoLimit.Line);
        Assert.Equal("No limit", GoalWords.BudgetName(new GoalBudgetBody()));
        Assert.Equal("2 million tokens · no time limit · no tool call limit · 300 requests", GoalPreset.Describe(new GoalBudgetBody(2_000_000, ModelRequests: 300)));
        Assert.Equal("2 million tokens · 4 hours · 500 tool calls · 300 requests", GoalPreset.Standard.Line);
        Assert.Equal(string.Create(System.Globalization.CultureInfo.CurrentCulture, $"20 million tokens · 16 hours · {5_000:N0} tool calls · {3_000:N0} requests"), GoalPreset.Overnight.Line);
        Assert.Same(GoalPreset.Standard, GoalPreset.Of("nonsense"));
    }

    [Fact]
    public void A_choice_is_kept_for_its_folder_across_a_restart_and_another_folder_keeps_the_defaults()
    {
        string folder = Directory.CreateTempSubdirectory("ag1s-goals-").FullName;
        try
        {
            string file = GoalChoices.FileIn(folder);
            GoalChoices first = GoalChoices.Load(file);
            var chosen = new GoalChoice("the tests pass\nthe notes are tidy", GoalPreset.CustomKey, new GoalBudgetBody(3_000_000, 7_200_000, 250, 120));
            first.Set("wsp_one", chosen);
            first.Set("wsp_two", GoalChoice.Default with { Preset = "overnight" });

            GoalChoices again = GoalChoices.Load(file);

            Assert.Equal(chosen, again.For("wsp_one"));
            Assert.Equal(["the tests pass", "the notes are tidy"], again.For("wsp_one").CriteriaList);
            Assert.Equal(GoalPreset.Overnight.Budgets, again.For("wsp_two").Budgets);
            Assert.Equal(GoalChoice.DefaultFor(priced: true), again.For("wsp_three"));
            Assert.Equal(GoalChoice.DefaultFor(priced: true), again.For(null));
            Assert.Equal("Custom budget · 2 criteria", again.For("wsp_one").Summary);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public void A_file_that_cannot_be_read_gives_the_defaults()
    {
        string folder = Directory.CreateTempSubdirectory("ag1s-goals-").FullName;
        try
        {
            string file = GoalChoices.FileIn(folder);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "{ not json");

            Assert.Equal(GoalChoice.DefaultFor(priced: true), GoalChoices.Load(file).For("wsp_one"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Numbers_are_read_as_typed_and_a_choice_that_would_not_start_says_why_in_one_line()
    {
        Assert.Equal(2_000_000, GoalNumbers.Whole("2,000,000"));
        Assert.Equal(2_000_000, GoalNumbers.Whole("2 000 000"));
        Assert.Null(GoalNumbers.Whole("lots"));
        Assert.Equal(9_000_000, GoalNumbers.Hours("2.5"));
        Assert.Equal(9_000_000, GoalNumbers.Hours("2,5"));
        Assert.Null(GoalNumbers.Hours("soon"));

        Assert.Null(GoalChoice.Default.Problem);
        // There is no highest limit (row D-P8-115): numbers far past the old maximum start a goal; only nonsense is refused.
        Assert.Null((GoalChoice.Default with { Preset = GoalPreset.CustomKey, Custom = GoalPreset.Defaults with { Tokens = 300_000_000, WallClockMs = 200 * 3_600_000L } }).Problem);
        Assert.Equal("Tokens are at least 1, or leave the field empty for no limit.", (GoalChoice.Default with { Preset = GoalPreset.CustomKey, Custom = GoalPreset.Defaults with { Tokens = 0 } }).Problem);
        Assert.StartsWith("Hours of work are at least one minute", (GoalChoice.Default with { Preset = GoalPreset.CustomKey, Custom = GoalPreset.Defaults with { WallClockMs = 1_000 } }).Problem, StringComparison.Ordinal);
        Assert.StartsWith("Model requests are at least 1", (GoalChoice.Default with { Preset = GoalPreset.CustomKey, Custom = GoalPreset.Defaults with { ModelRequests = 0 } }).Problem, StringComparison.Ordinal);
        Assert.Equal("A goal takes at most 20 criteria; remove 1.", (GoalChoice.Default with { Criteria = string.Join('\n', Enumerable.Range(0, 21).Select(static n => "c" + n)) }).Problem);
        // A criterion has no length of its own any more (row D-P8-119): the composer checks nothing the Host decides.
        Assert.Null((GoalChoice.Default with { Criteria = new string('x', 20_000) }).Problem);
        Assert.Equal([new string('x', 20_000)], (GoalChoice.Default with { Criteria = new string('x', 20_000) }).CriteriaList);
    }

    [Fact]
    public void A_goal_request_starts_a_direct_goal_with_the_chosen_criteria_and_budgets()
    {
        var session = new Ag1.Domain.Ids.SessionId(0x60a1);
        GoalChoice choice = GoalChoice.Default with { Criteria = "  the tests pass \n\n", Preset = "long" };

        GoalStartBody body = new GoalRequest(choice.CriteriaList, choice.Budgets).Body(session, "Ship the parser");

        Assert.Equal((session, "Ship the parser", GoalModes.Direct, GoalPreset.LongRun.Budgets), (body.SessionId, body.Objective, body.Mode, body.Budgets));
        Assert.Equal(["the tests pass"], body.Criteria);
    }

    [Fact]
    public void A_folder_never_chosen_for_shows_the_Hosts_rule_for_the_model_and_sends_no_budgets_and_a_choice_made_wins()
    {
        string folder = Directory.CreateTempSubdirectory("ag1s-goals-").FullName;
        try
        {
            GoalChoices choices = GoalChoices.Load(GoalChoices.FileIn(folder));
            GoalChoice free = choices.For("wsp_one", priced: false);
            GoalChoice priced = choices.For("wsp_one", priced: true);

            // Row D-P8-115: a model that costs nothing starts with no limit, a priced one with Standard; the Host applies the same rule.
            Assert.Equal((GoalPreset.NoLimit.Key, "No limit", true), (free.Preset, free.BudgetName, free.IsDefault));
            Assert.Equal((GoalPreset.Standard.Key, "Standard budget"), (priced.Preset, priced.BudgetName));
            Assert.Null(free.Budgets);
            Assert.Null(new GoalRequest([], free.Budgets).Body(new Ag1.Domain.Ids.SessionId(0x60a2), "x").Budgets);

            // The default looked at and left as it was stays the rule; a preset chosen, even Standard on a free model, is the owner's.
            choices.Set("wsp_one", free);
            Assert.True(GoalChoices.Load(GoalChoices.FileIn(folder)).For("wsp_one", priced: true).IsDefault);
            choices.Set("wsp_one", free with { Preset = GoalPreset.Standard.Key, IsDefault = false });
            choices.Set("wsp_two", GoalChoice.Default with { Preset = GoalPreset.NoLimit.Key });

            GoalChoices again = GoalChoices.Load(GoalChoices.FileIn(folder));
            Assert.Equal(GoalPreset.Defaults, again.For("wsp_one", priced: false).Budgets);
            Assert.Equal(new GoalBudgetBody(), again.For("wsp_two", priced: true).Budgets);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Goals_json_of_an_earlier_build_still_loads_and_an_empty_number_is_kept_as_no_limit()
    {
        string folder = Directory.CreateTempSubdirectory("ag1s-goals-").FullName;
        try
        {
            string file = GoalChoices.FileIn(folder);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            // As the build before row D-P8-115 wrote it: every number present.
            File.WriteAllText(file, """{ "wsp_old": { "criteria": "it builds", "preset": "custom", "tokens": 3000000, "wallClockMs": 7200000, "toolCalls": 250, "modelRequests": 120 } }""");
            GoalChoices choices = GoalChoices.Load(file);
            Assert.Equal(new GoalChoice("it builds", GoalPreset.CustomKey, new GoalBudgetBody(3_000_000, 7_200_000, 250, 120)), choices.For("wsp_old", priced: false));

            // A field left empty is no limit, written as null and read back as none; a field holding no number keeps what was there.
            GoalBudgetBody own = new(GoalNumbers.Field(string.Empty, GoalNumbers.Whole, 3_000_000L), GoalNumbers.Field("  ", GoalNumbers.Hours, 7_200_000L), GoalNumbers.Field("lots", GoalNumbers.Count, 250), GoalNumbers.Field("1,000", GoalNumbers.Count, 120));
            Assert.Equal(new GoalBudgetBody(null, null, 250, 1_000), own);
            choices.Set("wsp_old", choices.For("wsp_old", priced: false) with { Custom = own });
            Assert.Contains("\"tokens\": null", File.ReadAllText(file), StringComparison.Ordinal);
            GoalChoice back = GoalChoices.Load(file).For("wsp_old", priced: true);
            Assert.Equal(own, back.Budgets);
            Assert.Equal("Custom budget", back.BudgetName);
            Assert.Equal("no token limit · no time limit · 250 tool calls · " + 1_000.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + " requests", GoalPreset.Describe(own));
            Assert.Equal((string.Empty, string.Empty), (GoalNumbers.WholeText(null), GoalNumbers.HoursText(null)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
