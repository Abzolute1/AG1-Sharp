using Ag1.Kernel.Sessions;
using Ag1.Scenarios.Tests.Support;

namespace Ag1.Scenarios.Tests.Scenarios.P4;

/// <summary>
/// The fixed head of a request, the system prompt and every tool a session is offered, is paid on every request, and the owner's local
/// model works within 48,000 tokens. Tightened on 2026-12-03 from 11,077 estimated tokens to 8,763; the ceiling keeps that with a small
/// margin, so the head cannot creep back unnoticed. Since row D-P8-69 (2026-12-04) the ceiling binds what every session carries, and a
/// tool offered only with a connection (GitHub, the MCP servers, the desktop's preview pane) has its own stated allowance beside it, so it is not squeezed into a
/// telegram to fit. Since row D-P8-102 a session is shown the tools of a goal only once it has one, submit_plan only while a goal is
/// planned and submit_summary never in its list: the ceiling binds the largest list a session is shown, that of a goal being planned
/// (7,677 estimated tokens when it was set, from 8,178 for every session before), and a plain chat's smaller list has a lower ceiling of
/// its own (5,357 when it was set). Raising either is a decision, made together with <see cref="WindowTests"/>. Since 2026-12-10
/// web_download is shown only once a goal is not being planned, as submit_plan leaves: the largest lists are a goal being planned and
/// a goal at work, one tool apart (7,862 and 7,858 then), and a plain chat's list is the 15 tools it was (5,495 then). Since the plan's
/// drafts (2026-12-10) a goal being planned is not shown write, edit and complete, which it cannot use, and submit_plan drafts step by
/// step: 7,062 then, so the largest list is a goal at work's (7,858). A goal that works an accepted plan is shown submit_plan, to cancel
/// a step with a reason, and not task_state, whose place the plan keeps: 7,802 then; a goal being planned 7,078. With the review and
/// the plan's revisions on the dev line (2026-12-11): a goal at work 7,865, a goal working its plan 7,809, a goal being planned 7,085,
/// a plain chat 5,495. With the owner's memory (2026-12-12) the memory tool says when to write about the user and where it is shown:
/// a plain chat reached 5,526 with a description on the scope field that repeated the tool's own, and is about 5,480 without it.
/// </summary>
public sealed class HeadCeilingTests
{
    private const int Ceiling = 7_900;

    /// <summary>What a plain chat, a session that has had no goal, may carry.</summary>
    private const int PlainChatCeiling = 5_500;

    /// <summary>
    /// What a reviewer's head carries (2026-12-10): the system prompt, its six tools (the five reading tools and verdict) and its
    /// instructions, which open its conversation: 3,245 estimated tokens when it was set, against 7,858 for a goal at work.
    /// </summary>
    private const int ReviewerCeiling = 3_300;

    /// <summary>What the github tool may add to the head of a session that has a GitHub connection.</summary>
    private const int GitHubAllowance = 1_000;

    /// <summary>What the MCP tools may add to the head of a session with an MCP server.</summary>
    private const int McpAllowance = 500;

    /// <summary>What the preview tool may add to the head of a session loaded while the desktop shows previews (plan revision 167).</summary>
    private const int PreviewAllowance = 700;

    private static string[] Always(params string[] hidden) => [.. Ag1.Tools.Catalog.ToolCatalog.CreateDefault().Entries.Select(static entry => entry.Name).Where(name => !OfferedCatalog.GitHubTools.Contains(name, StringComparer.Ordinal) && !OfferedCatalog.McpTools.Contains(name, StringComparer.Ordinal) && !OfferedCatalog.PreviewTools.Contains(name, StringComparer.Ordinal) && !hidden.Contains(name, StringComparer.Ordinal))];

    [Fact]
    public void The_head_every_session_carries_stays_under_its_ceiling_and_each_connected_tool_within_its_own_allowance()
    {
        // The largest lists: a goal at work is shown everything but submit_summary and submit_plan, a goal being planned everything but
        // submit_summary, web_download and the tools that change the workspace or complete.
        string[] always = Always("submit_summary", "submit_plan");
        int carried = ScenarioWindow.HeadTokens(always);

        Assert.InRange(carried, 1, Ceiling);
        Assert.InRange(ScenarioWindow.HeadTokens(Always(["submit_summary", ShownTools.WebDownload, .. ShownTools.ChangeTools])), 1, Ceiling);
        Assert.InRange(ScenarioWindow.HeadTokens(Always("submit_summary", "task_state")), 1, Ceiling);
        Assert.InRange(ScenarioWindow.HeadTokens([.. always, .. OfferedCatalog.GitHubTools]) - carried, 1, GitHubAllowance);
        Assert.InRange(ScenarioWindow.HeadTokens([.. always, .. OfferedCatalog.McpTools]) - carried, 1, McpAllowance);
        Assert.InRange(ScenarioWindow.HeadTokens([.. always, .. OfferedCatalog.PreviewTools]) - carried, 1, PreviewAllowance);
    }

    [Fact]
    public void A_plain_chat_carries_the_smaller_list_under_its_own_lower_ceiling()
    {
        string[] plain = Always([.. ShownTools.GoalTools, .. ShownTools.ExecutionTools, "submit_plan", "submit_summary"]);

        Assert.Equal(15, plain.Length);
        Assert.InRange(ScenarioWindow.HeadTokens(plain), 1, PlainChatCeiling);
        Assert.True(ScenarioWindow.HeadTokens(plain) < ScenarioWindow.HeadTokens(Always(["submit_summary", ShownTools.WebDownload, .. ShownTools.ChangeTools])));
    }

    [Fact]
    public void A_reviewer_carries_its_six_tools_and_its_instructions_under_its_own_ceiling_and_no_session_is_offered_verdict()
    {
        Assert.DoesNotContain(Ag1.Tools.Catalog.ToolCatalog.CreateDefault().Entries, static entry => entry.Name is "verdict");
        byte[] tools = Contracts.Model.ModelCodec.EncodeTools([.. Ag1.Tools.Catalog.ToolCatalog.CreateDefault().Entries
            .Where(static entry => Kernel.Review.ReviewCatalog.Reading.Contains(entry.Name, StringComparer.Ordinal))
            .Concat(Ag1.Tools.Catalog.ToolCatalog.CreateVerdict().Entries)
            .Select(static entry => entry.ToDefinition())]);
        int units = Kernel.Context.SystemPrompt.Text.Length + System.Text.Encoding.UTF8.GetCharCount(tools) + Kernel.Review.ReviewPrompt.Instructions.Length;

        Assert.InRange((units + 2) / 3, 1, ReviewerCeiling);
    }
}
