using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Kernel.Goals;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>The plan's pure parts (2026-12-10): edits with <c>todo</c>'s shapes, the checks before the owner sees it, its canonical form.</summary>
public sealed class PlanValidatorTests
{
    private static readonly PlanFacts NoFacts = new([], [], [], 50);

    private static PlanStep Step(string id, string? check = "node t.js", string[]? produces = null, string[]? after = null, string[]? spec = null, string[]? exports = null) =>
        new(id, "Do " + id, produces ?? [id + ".js"], exports ?? [], check, null, null, after ?? [], spec ?? [], null);

    private static PlanDocument Plan(params PlanStep[] steps) => new("T", steps, []);

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    [Fact]
    public void A_sound_plan_has_no_problems()
    {
        Assert.Empty(PlanValidator.Problems(Plan(Step("S1"), Step("S2", after: ["S1"])), NoFacts));
    }

    [Theory]
    [InlineData("echo done")]
    [InlineData("true")]
    [InlineData("exit 0")]
    [InlineData("node test.js || true")]
    [InlineData("npm test; exit 0")]
    [InlineData("Write-Host ok")]
    public void A_check_that_cannot_fail_is_trivial(string check) => Assert.True(PlanValidator.Trivial(check));

    [Theory]
    [InlineData("node --test")]
    [InlineData("dotnet test")]
    [InlineData("node -e \"require('./a.js')\" && echo ok")]
    public void A_check_that_runs_something_is_not_trivial(string check) => Assert.False(PlanValidator.Trivial(check));

    [Fact]
    public void A_cycle_of_three_is_named_once()
    {
        IReadOnlyList<string> problems = PlanValidator.Problems(Plan(Step("A", after: ["C"]), Step("B", after: ["A"]), Step("C", after: ["B"])), NoFacts);

        Assert.Equal(["A, C, B are after each other in a circle"], problems);
    }

    [Fact]
    public void Capacity_paths_outside_the_workspace_and_unknown_verifiers_are_problems()
    {
        var facts = new PlanFacts([], [], ["tests"], 1);
        PlanStep pinned = Step("S2", check: null) with { Verifier = "build" };

        IReadOnlyList<string> problems = PlanValidator.Problems(Plan(Step("S1", produces: ["../x.js"]), pinned), facts);

        Assert.Contains("S1 produces '../x.js', which is not a path inside the workspace", problems, StringComparer.Ordinal);
        Assert.Contains("S2's verifier build is not pinned for this goal; pinned: tests", problems, StringComparer.Ordinal);
        Assert.Contains("the plan has 2 steps and the to-do list has room for 1 more open items; put small steps together", problems, StringComparer.Ordinal);
    }

    [Fact]
    public void A_step_does_not_name_a_check_that_judges_the_whole_goal()
    {
        // 2026-12-10: a rigorous goal's strength check and review run once every step is done, after the verifiers the steps name.
        var facts = new PlanFacts([], [], ["node.test"], 10) { Whole = ["node.strength", "review"] };
        PlanStep reviewed = Step("S1", check: null) with { Verifier = "review" };

        IReadOnlyList<string> problems = PlanValidator.Problems(Plan(reviewed), facts);

        Assert.Equal(["S1's verifier review judges the whole goal once every step is done, so no step names it; give the step a check of its own or one of: node.test"], problems);
    }

    [Fact]
    public void Exports_must_be_in_the_cited_lines_as_whole_words()
    {
        var spec = new SpecReading("SPEC.md", 10, [], new Dictionary<int, string> { [3] = "export function createStoreX()", [4] = "`listTasks(filter)` returns" });
        var facts = new PlanFacts([spec], [], [], 50);

        IReadOnlyList<string> problems = PlanValidator.Problems(Plan(Step("S1", exports: ["createStore", "listTasks(filter)"], spec: ["SPEC.md:3-4"])), facts);

        Assert.Equal(["S1 exports 'createStore', which SPEC.md:3-4 does not contain"], problems);
    }

    [Fact]
    public void Named_paths_need_a_folder_and_an_extension()
    {
        Assert.Equal(["site/app.js", "src/data/store.mjs"], PlanValidator.NamedPaths("Build site/app.js with Node.js, e.g. src/data/store.mjs; see https://x.org/a.html."));
    }

    [Fact]
    public void Spec_places_parse_both_forms_and_refuse_the_rest()
    {
        Assert.Equal(new SpecPlace("SPEC.md", 165, 224), SpecPlace.Parse("SPEC.md:165-224"));
        Assert.Equal(new SpecPlace("docs/SPEC.md", 7, 7), SpecPlace.Parse("docs\\SPEC.md:7"));
        Assert.Null(SpecPlace.Parse("SPEC.md"));
        Assert.Null(SpecPlace.Parse("SPEC.md:9-3"));
        Assert.Null(SpecPlace.Parse("SPEC.md:0"));
    }

    [Fact]
    public void An_accepted_plan_changes_only_with_a_reason_and_a_cancelled_step_stays_marked()
    {
        PlanDocument plan = Plan(Step("S1"), Step("S2"));

        ToolException refused = Assert.Throws<ToolException>(() => new PlanEdits(plan, accepted: true).Apply("cancel", Json("""{"id":"S2"}""")));
        PlanDocument changed = new PlanEdits(plan, accepted: true).Apply("cancel", Json("""{"id":"S2","reason":"S1 covers it"}"""));

        Assert.Contains("$/reason: the plan is accepted, so op cancel needs reason", refused.Message, StringComparison.Ordinal);
        Assert.Equal("S1 covers it", changed.Steps[1].Cancelled);
        Assert.Equal(["S1"], [.. changed.Standing.Select(static step => step.Id)]);
    }

    [Fact]
    public void An_id_given_twice_or_badly_is_refused_and_new_ids_take_the_first_free_number()
    {
        PlanDocument plan = Plan(Step("S2"));

        PlanDocument added = new PlanEdits(plan, accepted: false).Apply("add", Json("""{"items":[{"text":"a"},{"text":"b"}]}"""));
        ToolException twice = Assert.Throws<ToolException>(() => new PlanEdits(plan, accepted: false).Apply("add", Json("""{"id":"S2","text":"again"}""")));
        ToolException bad = Assert.Throws<ToolException>(() => new PlanEdits(plan, accepted: false).Apply("add", Json("""{"id":"step one","text":"x"}""")));

        Assert.Equal(["S2", "S1", "S3"], [.. added.Steps.Select(static step => step.Id)]);
        Assert.Contains("$/id: the plan already has a step S2; send op update to change it", twice.Message, StringComparison.Ordinal);
        Assert.Contains("$/id: 'step one' is not a step id", bad.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_goal_names_at_most_eight_specification_files_each_once_and_accepts_its_plan_by_rule_only_when_planned_first()
    {
        var planned = new GoalSpec("Build it", [], Contracts.Events.GoalMode.PlanFirst, Specs: ["SPEC.md"], PlanByRule: true);
        planned.Validate();

        Assert.Contains("at most 8 specification files", Assert.Throws<MalformedValueException>(() => (planned with { Specs = [.. Enumerable.Range(0, 9).Select(static n => $"s{n}.md")] }).Validate()).Message, StringComparison.Ordinal);
        Assert.Contains("named twice", Assert.Throws<MalformedValueException>(() => (planned with { Specs = ["a.md", "a.md"] }).Validate()).Message, StringComparison.Ordinal);
        Assert.Contains("only for a plan-first goal", Assert.Throws<MalformedValueException>(() => (planned with { Mode = Contracts.Events.GoalMode.Direct }).Validate()).Message, StringComparison.Ordinal);
        Assert.Contains("The specification is SPEC.md: read all of it, and cite its lines in the steps.", planned.Statement(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_canonical_form_reads_back_the_same_and_an_old_plan_reads_as_steps_of_text()
    {
        PlanDocument plan = new("Title", [Step("S1", spec: ["SPEC.md:1-2"]) with { Expect = "ok", Group = "g" }], [new PlanDecision("D1", "x")]);

        PlanDocument back = PlanDocument.Parse(plan.Canonical());
        PlanDocument old = PlanDocument.Parse(Encoding.UTF8.GetBytes("""{"title":"Old","steps":["Read","Write"],"risks":["r"]}"""));

        Assert.Equal(plan.Canonical(), back.Canonical());
        Assert.Equal(["S1", "S2"], [.. old.Steps.Select(static step => step.Id)]);
        Assert.Equal("Write", old.Steps[1].Text);
    }
}
