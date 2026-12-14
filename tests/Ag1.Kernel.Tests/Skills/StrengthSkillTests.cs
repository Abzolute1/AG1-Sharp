using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using Ag1.Tools.Data;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// A failed strength check names the bundled skill <c>strengthen-tests</c> when the session's model is given it (skills of 2026-12-10).
/// Whether it is given is a fact of the check call: the Kernel adds <c>skill</c> to the host arguments it records only then, the tool
/// host copies it into the result it writes, and the text the model reads is rendered from that result alone, so the journal says the same
/// on every reading. A session given the skill reads one sentence more at the end of the "not noticed" paragraph; a session whose shelf
/// lacks it (disabled, or never installed), whose model may not invoke it, or that has no skills at all, reads exactly what it read before.
/// </summary>
public sealed class StrengthSkillTests
{
    private const string Sentence = " The skill strengthen-tests shows how to write a test for each kind of change, with a worked example: read skill:strengthen-tests before you change the tests.";

    private const string Paragraph = "Any edit of the sources or tests draws a new set of changes.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, bool> Shelves => new()
    {
        { "installed", true },
        { "disabled or absent", false },
        { "hidden from the model", false },
        { "no skills", false },
    };

    [Theory]
    [MemberData(nameof(Shelves))]
    public async Task A_failed_check_names_the_skill_only_when_the_model_is_given_it(string shelf, bool named)
    {
        var model = new ReactiveModel(
            _ => Call("check", """{"kind":"strength","verifier":"node"}"""),
            _ => ModelScript.Say("Seen."),
            _ => ModelScript.Say("Seen."),
            _ => ModelScript.Say("Seen."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "npm.cmd");
        bench.Tools.Environment = bench.Tools.Environment with { Interpreters = [.. bench.Tools.Environment.Interpreters, ScriptedToolHost.Pinned("cmd", "C:/Windows/System32/cmd.exe")] };
        bench.Tools.Files["package.json"] = """{"name":"calc","scripts":{"test":"node --test"}}""";
        bench.Options = bench.Options with { Skills = Shelf(shelf) };
        var sent = new List<JsonElement>();
        bench.Tools.On("check", call =>
        {
            sent.Add(call.Arguments.Clone());
            return StrengthAsync(call);
        });
        SessionActor session = await bench.StartSessionAsync();

        // check is offered only while a goal runs; a rigorous goal pins the node profile's strength check.
        await session.StartGoalAsync(new GoalSpec("Make add correct", [], GoalMode.Direct, Rigorous: true), Ct);

        JsonElement arguments = Assert.Single(sent);
        string result = Result(model, 1);
        if (named)
        {
            Assert.Equal(StrengthCheckSkill, arguments.GetProperty("skill").GetString());
            Assert.Contains(Paragraph + Sentence + "\nsrc/calc.js:1\n", result, StringComparison.Ordinal);
        }
        else
        {
            Assert.False(arguments.TryGetProperty("skill", out _));
            Assert.Contains(Paragraph + "\nsrc/calc.js:1\n", result, StringComparison.Ordinal);
            Assert.DoesNotContain("strengthen-tests", result, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_passed_check_and_a_check_that_measured_nothing_name_no_skill()
    {
        StrengthSummary passed = new(20, 20, 20, [], 1, 1, "seed", 1_000);
        StrengthSummary broken = new(0, 0, 0, [], 1, 1, "seed", null, "not measured: the tests failed in the unchanged copy");

        Assert.DoesNotContain("strengthen-tests", new StrengthData("node", 0, false, false, 0, "", "", passed, StrengthCheckSkill).Render(), StringComparison.Ordinal);
        Assert.DoesNotContain("strengthen-tests", new StrengthData("node", 1, false, false, 0, "", "", broken, StrengthCheckSkill).Render(), StringComparison.Ordinal);
        Assert.Equal(
            new StrengthData("node", 1, false, false, 0, "", "", passed).Render(),
            new StrengthData("node", 1, false, false, 0, "", "", passed, StrengthCheckSkill).Render());
    }

    [Fact]
    public void A_result_without_the_skill_is_written_as_before()
    {
        StrengthData data = new("node", 1, false, false, 0, "", "", new StrengthSummary(1, 2, 2, [], 1, 1, "seed", 1_000));

        Assert.DoesNotContain("skill", ToolJson.WriteData(data).GetRawText(), StringComparison.Ordinal);
        Assert.Equal(StrengthCheckSkill, ToolJson.ReadData<StrengthData>(ToolJson.WriteData(data with { Skill = StrengthCheckSkill }))!.Skill);
    }

    private static string StrengthCheckSkill => Ag1.Kernel.Verification.StrengthCheck.HelpSkill;

    internal static SkillShelf? Shelf(string shelf) => shelf switch
    {
        "installed" => new ShelvedSkills().Add("strengthen-tests", "---\nname: strengthen-tests\ndescription: Strengthens tests.\n---\nBody.\n").Add("release-notes", "---\nname: release-notes\ndescription: Writes release notes.\n---\nBody.\n").Shelf(),
        "disabled or absent" => new ShelvedSkills().Add("release-notes", "---\nname: release-notes\ndescription: Writes release notes.\n---\nBody.\n").Shelf(),
        "hidden from the model" => new ShelvedSkills().Add("strengthen-tests", "---\nname: strengthen-tests\ndescription: Strengthens tests.\ndisable-model-invocation: true\n---\nBody.\n").Shelf(modelInvocable: false),
        _ => null,
    };

    /// <summary>A failed strength check as the tool host answers it: the <c>skill</c> it was sent copied into the result it writes.</summary>
    internal static async ValueTask<ToolHostResult> StrengthAsync(ScriptedCall call)
    {
        string? skill = call.Arguments.TryGetProperty("skill", out JsonElement named) ? named.GetString() : null;
        var summary = new StrengthSummary(19, 20, 20, [new StrengthChangeData("src/calc.js", 1, "a + b", "a - b")], 1, 1, "seed", 1_000);
        var data = new StrengthData("node", 1, false, false, 0, string.Empty, string.Empty, summary, skill);
        byte[] report = Encoding.UTF8.GetBytes(data.Render());
        await call.Output.WriteAsync(new ToolOutputChunk(ToolStreams.Output, report, Seq: 0), call.Cancellation);
        data = data with { OutputBytes = report.Length, OutputSha256 = Convert.ToHexStringLower(SHA256.HashData(report)), Tail = Encoding.UTF8.GetString(report) };
        return ScriptedToolHost.Result(
            ToolStatus.Succeeded,
            new ToolReceipt("check", EffectCertainty.Committed, null, null, [new StreamSummary(ToolStreams.Output, report.Length, new Sha256Digest(SHA256.HashData(report)))], ToolJson.WriteData(data)),
            1);
    }
}
