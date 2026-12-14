using Ag1.Contracts.Events;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Kernel.Goals;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// A goal's first prompt is the Kernel's statement to the model; the owner's message shows the goal and its criteria without the lines
/// written for the model ("Mode: direct." in the owner's bubble, the craft audit of 2026-12-11).
/// </summary>
public sealed class GoalStatementTests
{
    [Theory]
    [InlineData(GoalMode.Direct, false, false)]
    [InlineData(GoalMode.PlanFirst, false, false)]
    [InlineData(GoalMode.Direct, true, true)]
    [InlineData(GoalMode.PlanFirst, true, false)]
    public void The_owners_message_shows_the_goal_and_its_criteria_without_the_Kernels_lines(GoalMode mode, bool tests, bool rigorous)
    {
        string statement = new GoalSpec("Make the build green", ["All tests pass", "No warning"], mode, tests, Rigorous: rigorous).Statement();

        var prompt = new PromptBlock("t1");
        prompt.Show(statement, cut: false, reader: null, pastes: []);

        Assert.Equal("Goal: Make the build green\nAcceptance criteria:\n1. All tests pass\n2. No warning", prompt.Text);
    }

    [Fact]
    public void A_plan_first_goal_with_specification_files_loses_the_line_that_names_them()
    {
        // The Kernel's plan-first line goes on to name the specification files, so no fixed text matches it whole.
        string statement = new GoalSpec("Build the lending manager", ["The checker passes"], GoalMode.PlanFirst, Rigorous: true, Specs: ["SPEC.md", "docs/RULES.md"]).Statement();
        Assert.Contains("SPEC.md, docs/RULES.md", statement, StringComparison.Ordinal);

        Assert.Equal("Goal: Build the lending manager\nAcceptance criteria:\n1. The checker passes", GoalStatement.Shown(statement));
    }

    [Fact]
    public void A_goal_without_criteria_shows_its_objective_alone()
    {
        string statement = new GoalSpec("Tidy the notes", [], GoalMode.Direct).Statement();

        Assert.Equal("Goal: Tidy the notes", GoalStatement.Shown(statement));
    }

    [Fact]
    public void The_same_words_in_the_owners_own_message_are_kept()
    {
        // Only a goal's statement loses them, and only at its end: the owner may write the words themself.
        Assert.Equal("Mode: direct.", GoalStatement.Shown("Mode: direct."));
        Assert.Equal("Write this down\nMode: direct.", GoalStatement.Shown("Write this down\nMode: direct."));
        Assert.Equal("Goal: say \"Mode: direct.\"\nMode: direct. is a line\n1. a", GoalStatement.Shown("Goal: say \"Mode: direct.\"\nMode: direct. is a line\n1. a"));
        Assert.Equal("Mode: plan first. Read and investigate only; nothing can change the workspace until the user accepts the plan.", GoalStatement.Shown("Mode: plan first. Read and investigate only; nothing can change the workspace until the user accepts the plan."));
    }
}
