using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Skills;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// <c>read</c> with a <c>skill:</c> path (skills of 2026-12-10): the Kernel reads the skill from the Host, never the tool host; the model is
/// given it in the skill's frame, not the envelope of untrusted content; <c>skill.loaded</c> records it with trigger <c>model</c>; and a
/// skill that is not given is refused in one sentence that says why and what the model can do. The list is in the tail of every request.
/// </summary>
public sealed class SkillReadTests
{
    private const string Notes = "---\nname: release-notes\ndescription: Writes release notes.\n---\nRead the commits since the last tag.\nGroup them by kind.\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_read_skill_is_given_in_its_frame_and_recorded_and_the_tool_host_never_sees_it()
    {
        var skills = new ShelvedSkills().Add("release-notes", Notes, files: ("references/style.md", "Short lines.\n"));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"skill:release-notes"}""")),
            ModelScript.Call(("c2", "read", """{"path":"skill:release-notes/references/style.md"}""")),
            ModelScript.Say("Done."));
        bench.Options = bench.Options with { Skills = skills.Shelf() };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Go on with the work.", Ct);

        Assert.Empty(bench.Tools.ToolCalls);
        Assert.EndsWith("<skills>\n" + SkillSection.Header + "\nrelease-notes: Use for release-notes.\n</skills>", bench.Model.Requests[0].Tail(), StringComparison.Ordinal);
        Assert.All(bench.Model.Requests.Skip(1), static request => Assert.EndsWith("\nrelease-notes: Use for release-notes.\n" + SkillSection.InUseLead + "release-notes\n</skills>", request.Tail(), StringComparison.Ordinal));
        IReadOnlyList<ToolResultMessage> results = bench.Model.Requests[2].ToolResults();
        Assert.Equal(
            "<skill name=\"release-notes\" from=\"ag1\" sha256=\"" + ShelvedSkills.DigestOf("release-notes") + "\">\n" + SkillFrame.ReadLine + "\n"
            + "Its other files: references/style.md. Read one with read, path \"skill:release-notes/<file>\".\n\n"
            + "Read the commits since the last tag.\nGroup them by kind.\n</skill>",
            results[0].Content);
        Assert.False(results[0].IsError);
        Assert.StartsWith("<skill name=\"release-notes\" file=\"references/style.md\" from=\"ag1\"", results[1].Content, StringComparison.Ordinal);
        Assert.DoesNotContain("<untrusted", results[0].Content + results[1].Content, StringComparison.Ordinal);

        SkillLoaded[] loads = [.. (await bench.EventsAsync(session.SessionId)).OfType<SkillLoaded>()];
        Assert.Equal(2, loads.Length);
        Assert.All(loads, static load => Assert.Equal(SkillTriggers.Model, load.Trigger));
        Assert.All(loads, static load => Assert.NotNull(load.OperationId));
        Assert.Null(loads[0].File);
        Assert.Equal("references/style.md", loads[1].File);
        Assert.Equal(ShelvedSkills.DigestOf("release-notes"), loads[0].Digest.ToString());
    }

    [Theory]
    [InlineData("skill:absent", "No skill named absent is installed; go on without it, and tell the user if they expected it.")]
    [InlineData("skill:off", "The skill off is installed but the user has not enabled it; go on without it, and tell the user they can enable it.")]
    [InlineData("skill:moved", "The skill moved changed after the user enabled it, so it is not given until they enable it again; go on without it, and tell the user.")]
    [InlineData("skill:deploy", "The skill deploy is one only the user starts, with /deploy; go on without it, and tell the user they can run /deploy if it would help.")]
    [InlineData("skill:broken", "The skill broken cannot be used (its SKILL.md has no description); go on without it, and tell the user.")]
    [InlineData("skill:release-notes/nothing.md", "The skill release-notes has no file nothing.md; it has no file but its instructions, read {\"path\":\"skill:release-notes\"}.")]
    [InlineData("skill:Bad Name", "skill:Bad Name does not name a skill; give its name as the skills list shows it, as in skill:name, or a file of it, as in skill:name/references/guide.md.")]
    public async Task A_skill_that_is_not_given_is_refused_in_one_sentence(string path, string sentence)
    {
        var skills = new ShelvedSkills().Add("release-notes", Notes)
            .Add("off", Notes, SkillLookupState.Disabled).Add("moved", Notes, SkillLookupState.Changed)
            .Add("deploy", Notes, SkillLookupState.OwnerOnly).Add("broken", Notes, SkillLookupState.Unusable);
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", "{\"path\":\"" + path + "\"}")),
            ModelScript.Say("Done."));
        bench.Options = bench.Options with { Skills = skills.Shelf() };
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Go.", Ct);

        ToolResultMessage result = Assert.Single(bench.Model.Requests[1].ToolResults());
        Assert.True(result.IsError);
        Assert.Contains(sentence, result.Content, StringComparison.Ordinal);
        Assert.Empty(bench.Tools.ToolCalls);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<SkillLoaded>());
    }

    [Fact]
    public async Task A_session_given_no_skills_refuses_a_skill_read_and_has_no_list()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"skill:release-notes"}""")),
            ModelScript.Say("Done."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Go.", Ct);

        Assert.All(bench.Model.Requests, static request => Assert.DoesNotContain("<skills>", request.Tail(), StringComparison.Ordinal));
        Assert.Contains(SkillRefusals.NoSkills, Assert.Single(bench.Model.Requests[1].ToolResults()).Content, StringComparison.Ordinal);
        Assert.Empty(bench.Tools.ToolCalls);
    }

    [Fact]
    public async Task A_history_rebuilt_after_a_restart_gives_the_skill_in_the_same_frame()
    {
        var skills = new ShelvedSkills().Add("release-notes", Notes);
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", """{"path":"skill:release-notes"}""")),
            ModelScript.Say("Done."),
            ModelScript.Say("Again."));
        bench.Options = bench.Options with { Skills = skills.Shelf() };
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Go.", Ct);
        string live = bench.Model.Requests[1].ToolResults()[0].Content;

        await bench.CrashAndRestartAsync();
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.PromptAsync("More.", Ct);

        Assert.Equal(live, bench.Model.Requests[^1].ToolResults()[0].Content);
    }
}
