using Ag1.Contracts.Events;
using Ag1.Domain.Authority;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// The files a goal names, checked against the plan (2026-12-11, after the trial of session ses_01a2640f…, whose goal is used here word
/// for word): a step that produces one under a folder produces it; one that exists already is not asked for; one the goal only runs or
/// reads may be declared, in a decision the owner reads with the plan, not this work's to make; one the goal asks to be made is still
/// refused until a step makes it, whatever a decision says.
/// </summary>
public sealed class PlanNamedFilesTests
{
    private const string Objective = """
        Build Quillstack, a dependency-free static documentation-site generator for Node.js, in this workspace. SPEC.md is the complete and exact specification: read all of it before you write any code, and re-read the relevant section before each module. package.json and the sample pages in content/ are given; do not change package.json.

        Work module by module, in the order of SPEC.md sections 3 to 17. Keep your to-do list current: one item per module, plus the sample-site checks and the final verification. Mark an item in progress when you start it and done only when its tests pass. Write each module's tests together with its code, in test/<topic>-tests.mjs as SPEC.md section 18 describes: include every worked example of that section and the awkward cases (nesting, escaping, ordering, ties, empty input, exact error messages). Run npm test after every module and fix failures before you move on. When a test and SPEC.md disagree, SPEC.md wins.

        When every module exists, run node bin/quillstack.mjs build on the sample site. It must print "built 8 of 8 pages into dist" with nothing on stderr, and node bin/quillstack.mjs check --drafts must pass. Then open dist/index.html with the preview tool and look at it: follow a few links, and open a page with a table, nested lists and a blockquote (guide/writing-pages.html, guide/configuration.html). Open dist/search.html, type a query such as conf into the search box, and confirm that results appear and link to the right pages. Fix anything that does not match SPEC.md.

        Finish only when npm test passes (its last line is PASS <n> tests, with n at least 120), the sample site builds with no errors or warnings, and you have checked the pages in the preview. After your last change, run the project's test verifier with the check tool and call complete with its passing receipt. Do not stop to ask for confirmation: the specification answers every question, and where it seems unclear, choose the reading that matches its worked examples.
        """;

    private static readonly string[] Criteria =
    [
        "npm test exits with code 0 and its last line is PASS <n> tests with n of at least 120; the tests are in test/*-tests.mjs and cover every module of SPEC.md, including its worked examples.",
        "Every file and export listed in SPEC.md (section 1.3 and the Exports line of each section) exists with exactly the names and signatures given, and behaves as the numbered rules say.",
        "node bin/quillstack.mjs build on the sample site prints exactly \"built 8 of 8 pages into dist\" with nothing on stderr, and node bin/quillstack.mjs check --drafts prints \"check passed: 9 pages\".",
        "dist/index.html, at least two content pages and dist/search.html were inspected with the preview tool, and a search query on the search page showed results that link to the right pages.",
        "package.json is unchanged and the project uses only modules built into Node.",
        "The goal completes with a passing test receipt and without a post-acceptance cleanup tail.",
        "NON-NEGOTIABLE DELIVERY CONTRACT: retain every requirement below on every continuation. A fallback, self-authored substitute, or honest limitation does not satisfy a named source, engine, dataset, integration, or verification requirement. If a requirement cannot be met after its evidenced attempt chain, state it as an unmet blocker; do not silently redefine it.",
        "NON-NEGOTIABLE REQUIREMENT: Implement SPEC.md exactly as written (every numbered rule, every exact output string and error message), in the files and with the exports it names, using only modules built into Node and without changing package.json.",
        "NON-NEGOTIABLE REQUIREMENT: Deliver a test suite run by npm test (test/run.mjs over test/*-tests.mjs) with at least 120 passing test cases, and see it pass, together with a warning-free build of the sample site, before calling complete.",
        "Delivery contract: before completion, create the required roots (bin/quillstack.mjs, test/run.mjs, dist/index.html, dist/search.html) and make every local HTML, CSS, and ES-module reference from those roots resolve. The supervisor will run build/Test-DevArtifactContract.ps1 before review.",
    ];

    private const string Steps = """{"op":"add","items":[{"text":"The command line","produces":["bin/quillstack.mjs","test/run.mjs"],"check":"npm test","expect":"PASS"},{"text":"Build the sample site and look at it","produces":["dist/index.html","dist/search.html","dist/guide/writing-pages.html","dist/guide/configuration.html"],"check":"node bin/quillstack.mjs build","expect":"built 8 of 8 pages into dist","after":["S1"]}]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_trials_goal_asks_only_about_the_supervisors_script_and_a_decision_that_it_is_not_this_works_to_make_answers_it()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", Steps),
            _ => Call("submit_plan", """{"op":"submit","title":"Build Quillstack"}"""),
            _ => Call("submit_plan", """{"op":"decide","text":"build/Test-DevArtifactContract.ps1 is not this work's to make: the goal says the supervisor runs it before review."}"""),
            _ => Call("submit_plan", """{"op":"submit","title":"Build Quillstack"}"""),
            _ => ModelScript.Say("Waiting."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec(Objective, Criteria, GoalMode.PlanFirst), Ct);

        string refusal = Result(model, 2);
        Assert.Contains("1) build/Test-DevArtifactContract.ps1 is named by the goal and produced by no step. The goal only runs or reads it: if it is not this work's to make, say so with op decide, text \"build/Test-DevArtifactContract.ps1 is not this work's to make: <why>\", which the owner reads with the plan; else add it to the produces of the step that makes it", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("guide/writing-pages.html", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("guide/configuration.html", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("; 2) ", refusal, StringComparison.Ordinal);

        ApprovalView shown = Assert.Single(bench.Presenter.Shown);
        Assert.Contains(shown.Fields, static field => string.Equals(field.Label, "Decision D1", StringComparison.Ordinal) && field.Value.StartsWith("build/Test-DevArtifactContract.ps1 is not this work's to make: ", StringComparison.Ordinal));
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<PlanAccepted>());
    }

    [Fact]
    public async Task A_file_the_goal_asks_to_be_made_is_refused_until_a_step_makes_it_whatever_a_decision_says_and_one_that_exists_is_not_asked_for()
    {
        var model = new ReactiveModel(
            _ => Call("submit_plan", """{"op":"add","items":[{"text":"The page","produces":["site/index.html"],"check":"node test/page.js"}]}"""),
            _ => Call("submit_plan", """{"op":"decide","text":"dist/report.html is not this work's to make: another team writes it."}"""),
            _ => Call("submit_plan", """{"op":"submit","title":"The page"}"""),
            _ => ModelScript.Say("Fixing."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        bench.Tools.Files["docs/notes.md"] = "notes";
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new GoalSpec("Build site/index.html and create dist/report.html. Update docs/notes.md.", [], GoalMode.PlanFirst), Ct);

        string refusal = Result(model, 3);
        Assert.Contains("1) dist/report.html is named by the goal and produced by no step", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("The goal only runs or reads it", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("docs/notes.md", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("site/index.html", refusal, StringComparison.Ordinal);
        Assert.Empty(bench.Presenter.Shown);
    }

    [Theory]
    [InlineData("build/Test-DevArtifactContract.ps1", true)]
    [InlineData("guide/writing-pages.html", true)]
    [InlineData("bin/quillstack.mjs", false)]
    [InlineData("test/run.mjs", false)]
    [InlineData("dist/index.html", false)]
    [InlineData("dist/search.html", false)]
    public void In_the_trials_goal_only_what_is_run_or_opened_and_never_made_is_use_only(string path, bool useOnly)
    {
        string said = string.Join("\n", [Objective, .. Criteria]);

        Assert.Contains(path, PlanValidator.NamedPaths(said), StringComparer.Ordinal);
        Assert.Equal(useOnly, PlanValidator.UseOnly(said, path));
    }

    [Theory]
    [InlineData("The supervisor will run build/check.ps1 before review.", true)]
    [InlineData("Read docs/api.md first.", true)]
    [InlineData("Create build/check.ps1 and run build/check.ps1.", false)]
    [InlineData("Write src/app.js.", false)]
    [InlineData("src/app.js holds the code.", false)]
    [InlineData("A suite run by tools/run.mjs.", false)]
    public void A_path_is_use_only_when_every_mention_runs_or_reads_it(string text, bool useOnly)
    {
        string path = Assert.Single(PlanValidator.NamedPaths(text));

        Assert.Equal(useOnly, PlanValidator.UseOnly(text, path));
    }

    [Fact]
    public void A_decision_answers_for_a_use_only_file_only_when_it_names_it_and_says_why()
    {
        var facts = new PlanFacts([], ["build/check.ps1"], [], 50) { UseOnly = ["build/check.ps1"] };
        PlanStep step = new("S1", "Do it", ["a.js"], [], "node a.js", null, null, [], [], null);
        PlanDocument plain = new("T", [step], []);

        Assert.Single(PlanValidator.Problems(plain, facts));
        Assert.Single(PlanValidator.Problems(plain with { Decisions = [new PlanDecision("D1", "build/check.ps1 is not this work's to make")] }, facts));
        Assert.Single(PlanValidator.Problems(plain with { Decisions = [new PlanDecision("D1", "It is not this work's to make: the supervisor's.")] }, facts));
        Assert.Empty(PlanValidator.Problems(plain with { Decisions = [new PlanDecision("D1", "build/check.ps1 is not this work’s to make: the supervisor runs it.")] }, facts));
        Assert.Empty(PlanValidator.Problems(plain with { Steps = [step with { Produces = ["tools/build/check.ps1"] }] }, facts with { UseOnly = [] }));
    }
}
