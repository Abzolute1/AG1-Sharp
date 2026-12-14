using Ag1.Contracts.Model;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// Reads meant for a skill that miss its form (skills of 2026-12-10). <c>skill:name/SKILL.md</c> reads the skill, as <c>skill:name</c> does.
/// A workspace path such as <c>skill/name</c> or <c>skills/name/SKILL.md</c> is read from the workspace, since a project may hold that
/// folder; when it is not there and a part of it names a skill the session is given, the failure ends with one line that gives the
/// exact form. A <c>skill:</c> path in the wrong case, with underscores or with a folder before the name is refused with that line.
/// </summary>
public sealed class SkillNearMissTests
{
    private const string Notes = "---\nname: release-notes\ndescription: Writes release notes.\n---\nGroup the commits by kind.\n";
    private const string Exact = "To read the skill release-notes, use exactly read {\"path\":\"skill:release-notes\"}.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("skill/release-notes")]
    [InlineData("skills/release-notes/SKILL.md")]
    [InlineData(".claude/skills/release-notes")]
    public async Task A_workspace_path_that_is_not_there_and_names_a_skill_is_told_the_exact_form(string path)
    {
        ToolResultMessage result = await ReadAsync(path, skills: true);

        Assert.True(result.IsError);
        Assert.Contains(Exact, result.Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("skill:Release_Notes", "skill:Release_Notes is not the form of a skill's path. " + Exact)]
    [InlineData("skill:skills/release-notes", "No skill named skills is installed. " + Exact)]
    public async Task A_skill_path_that_misses_the_form_is_refused_with_the_exact_form(string path, string sentence)
    {
        ToolResultMessage result = await ReadAsync(path, skills: true);

        Assert.True(result.IsError);
        Assert.Contains(sentence, result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Skill_name_slash_SKILL_md_reads_the_skill()
    {
        ToolResultMessage result = await ReadAsync("skill:release-notes/SKILL.md", skills: true);

        Assert.False(result.IsError);
        Assert.StartsWith("<skill name=\"release-notes\" from=\"ag1\"", result.Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"C:\Data\sessions\7\skills-staged\release-notes\references\style.md")]
    [InlineData("C:/Data/sessions/7/skills-staged/release-notes/references/style.md")]
    public async Task A_path_through_the_sessions_staged_skills_reads_that_file_of_the_skill(string path)
    {
        ToolResultMessage result = await ReadAsync(path, skills: true);

        Assert.False(result.IsError);
        Assert.StartsWith("<skill name=\"release-notes\" file=\"references/style.md\" from=\"ag1\"", result.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_workspace_file_at_such_a_path_is_read_as_a_file_and_a_session_without_skills_gets_no_line()
    {
        ToolResultMessage present = await ReadAsync("skills/release-notes/SKILL.md", skills: true, file: "Project skill.\n");
        ToolResultMessage without = await ReadAsync("skills/release-notes/SKILL.md", skills: false);

        Assert.False(present.IsError);
        Assert.Contains("Project skill.", present.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("skill:release-notes", present.Content, StringComparison.Ordinal);
        Assert.True(without.IsError);
        Assert.DoesNotContain("To read the skill", without.Content, StringComparison.Ordinal);
    }

    private static async Task<ToolResultMessage> ReadAsync(string path, bool skills, string? file = null)
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("c1", "read", "{\"path\":\"" + path.Replace("\\", "\\\\", StringComparison.Ordinal) + "\"}")),
            ModelScript.Say("Done."));
        if (skills)
        {
            bench.Options = bench.Options with { Skills = new ShelvedSkills().Add("release-notes", Notes, files: ("references/style.md", "Short lines.\n")).Shelf() };
        }

        if (file is not null)
        {
            bench.Tools.Files[path] = file;
        }

        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Go.", Ct);
        _ = await bench.EventsAsync(session.SessionId);
        return Assert.Single(bench.Model.Requests[1].ToolResults());
    }
}
