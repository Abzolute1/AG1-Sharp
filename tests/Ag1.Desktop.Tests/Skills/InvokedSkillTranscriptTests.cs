using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.Skills;

/// <summary>
/// 2026-12-11: a prompt that starts a skill with <c>/name</c> is journaled with the skill's whole text after the owner's words, in an
/// invoked-skill block, and a goal's opening message holds it after the goal's statement. The transcript is fed what a real Host records
/// and sends for both: the owner's bubble shows the owner's words (for a goal, the goal and its criteria), one "Using skill" line is under
/// it, and the skill's text is nowhere in the transcript.
/// </summary>
public sealed class InvokedSkillTranscriptTests
{
    private const string Folded = "folded-description";

    /// <summary>A sentence of the skill's body (tests/fixtures/skills/folded-description/SKILL.md).</summary>
    private const string Body = "Compare each heading of the template with the description.";

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Timeout = 120_000)]
    public async Task A_chat_prompt_and_a_goal_that_started_a_skill_show_the_owners_words_one_skill_line_and_none_of_the_skills_text()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        await owner.CallAsync<SkillInstallBody, SkillShowBody>(SkillMethods.Install, new SkillInstallBody(RepositoryPaths.Fixture("skills", Folded)));
        await owner.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Enable, new SkillRefBody(Folded));
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody chat = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Done.")));
        SessionInfoBody goal = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("Working on it."), ModelScript.Say("Still on it."), ModelScript.Say("On it.")));

        await owner.PromptAsync(chat.SessionId, "/" + Folded + " the notes of #12");
        await owner.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(goal.SessionId, "/" + Folded + " the description of #12", ["each heading is compared"], GoalModes.Direct));

        var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await using (shell)
        {
            await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken).WaitAsync(Bound, TestContext.Current.CancellationToken);
            await InlineUi.UntilAsync(shell, static view => view.Sessions.Count >= 2, Ct);

            TranscriptBlock[] chatBlocks = await BlocksAsync(shell, chat);
            TranscriptBlock[] goalBlocks = await BlocksAsync(shell, goal);

            // What the Host sends is the journaled prompt, skill block included: the transcript is fed the real thing.
            Assert.Contains(SkillBlocks.Opening, Assert.Single(shell.Conversation!.Turns.Take(1)).Prompt, StringComparison.Ordinal);

            Assert.Equal("/" + Folded + " the notes of #12", Assert.IsType<PromptBlock>(chatBlocks[0]).Text);
            Assert.Equal("Goal: /" + Folded + " the description of #12\nAcceptance criteria:\n1. each heading is compared", Assert.IsType<PromptBlock>(goalBlocks[0]).Text);
            foreach (TranscriptBlock[] blocks in (TranscriptBlock[][])[chatBlocks, goalBlocks])
            {
                Assert.Equal("Using skill " + Folded, Assert.Single(blocks.OfType<SkillBlock>()).Line);
                Assert.IsType<SkillBlock>(blocks[1]);
                PromptBlock prompt = Assert.Single(blocks.OfType<PromptBlock>());
                Assert.Empty(prompt.Pasted);
                Assert.DoesNotContain(Body, prompt.Text, StringComparison.Ordinal);
                Assert.DoesNotContain("invoked-skill", prompt.Text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void A_block_cut_by_the_Hosts_read_is_left_out_from_its_start_and_words_that_only_look_like_a_block_are_kept()
    {
        string block = SkillBlocks.Block("{\"skill\":\"x\",\"text\":\"" + Body + "\"}");

        Assert.Equal("/x go", InvokedSkill.OwnerWords("/x go\n\n" + block[..(block.Length / 2)]));
        Assert.Equal("/x go\n\nafter", InvokedSkill.OwnerWords("/x go\n\n" + block + "\n\nafter"));
        string forged = "say\n" + SkillBlocks.Opening + "3\">\nabcdef";
        Assert.Equal(forged, InvokedSkill.OwnerWords(forged));
    }

    private static async Task<TranscriptBlock[]> BlocksAsync(ShellViewModel shell, SessionInfoBody session)
    {
        string id = TypedId.Format(session.SessionId);
        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, id, StringComparison.Ordinal));
        ConversationViewModel conversation = shell.Conversation!;
        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count > 0 && !view.Turns[0].IsOpen, Ct);
        return [.. conversation.Transcript.Blocks];
    }
}
