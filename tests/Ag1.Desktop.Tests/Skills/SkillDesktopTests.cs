using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Skills;

/// <summary>
/// Skills in the desktop (skills of 2026-12-10): a turn that read skills shows one open-book line under its message, and a turn that read
/// none shows nothing new; the composer's <c>/</c> menu offers the skills the owner may start, best matches first, and closes on anything
/// that is not a name; the Skills page shows each skill's origin and why it is not given to a model, switches exactly that skill from
/// exactly its source, and gives a bundled skill that is not as shipped no switch.
/// </summary>
public sealed class SkillDesktopTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000e");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000e");
    private static readonly TurnId Second = TurnId.Parse("trn_0000000000000000000000000000000f");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_turn_that_read_skills_shows_one_book_line_under_its_message_and_a_turn_that_read_none_shows_none()
    {
        ConversationTurnBody[] turns = [Turn(First, 10, "/code-to-video a hash map", ["code-to-video", "strengthen-tests"]), Turn(Second, 20, "Thanks.", null)];
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script.Answer(UiMethods.ConversationRead, new ConversationBody(turns, More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);

        TranscriptBlock[] blocks = ui.Read(() => conversation.Transcript.Blocks.ToArray());
        SkillBlock line = Assert.Single(blocks.OfType<SkillBlock>());
        Assert.Equal("Using skills code-to-video, strengthen-tests", ui.Read(() => line.Line));
        Assert.IsType<PromptBlock>(blocks[Array.IndexOf(blocks, line) - 1]);
        Assert.Equal(TypedId.Format(First), line.TurnId);
        Assert.Equal("Using skill code-to-video", SkillBlock.LineOf(["code-to-video"]));
    }

    [Fact]
    public void The_slash_menu_offers_the_skills_the_owner_may_start_names_that_begin_with_the_typed_part_first()
    {
        SkillSummaryBody[] skills =
        [
            Skill("strengthen-tests"),
            Skill("code-to-video"),
            Skill("test-runner"),
            Skill("tested-off", SkillMethods.Disabled),
            Skill("test-hidden") with { UserInvocable = false },
        ];

        Assert.Equal(["code-to-video", "strengthen-tests", "test-runner"], SlashChoices.Of(skills, "/").Select(static skill => skill.Name), StringComparer.Ordinal);
        Assert.Equal(["test-runner", "strengthen-tests"], SlashChoices.Of(skills, "/test").Select(static skill => skill.Name), StringComparer.Ordinal);
        Assert.Empty(SlashChoices.Of(skills, "/test "));
        Assert.Empty(SlashChoices.Of(skills, "please /test"));
        Assert.Empty(SlashChoices.Of(skills, "/Test"));
        Assert.Empty(SlashChoices.Of(skills, "/nothing"));
        Assert.Equal("/code-to-video ", SlashChoices.Chosen(skills[1]));
    }

    [Fact]
    public void A_skill_row_says_where_it_comes_from_and_why_it_is_not_given_and_a_changed_bundled_skill_has_no_switch()
    {
        SkillRow shipped = SkillRow.Of(Skill("code-to-video", source: SkillMethods.Bundled) with { Note = "served as AG1 shipped it" });
        SkillRow broken = SkillRow.Of(Skill("code-to-video", SkillMethods.Changed, SkillMethods.Bundled) with { Note = "its folder is not as AG1 shipped it (starter/player.mjs (changed)); reinstall AG1 to have it again" });
        SkillRow changed = SkillRow.Of(Skill("release-notes", SkillMethods.Changed));
        SkillRow other = SkillRow.Of(Skill("release-notes", SkillMethods.Disabled, "project") with { Note = "the skill of this name enabled is the one from ag1, in C:\\data\\skills\\release-notes" });

        Assert.Equal(("Comes with AG1", true, true), (shipped.Line, shipped.IsOn, shipped.CanSwitch));
        Assert.Equal(("Comes with AG1 · not given to a model: its folder is not as AG1 shipped it (starter/player.mjs (changed)); reinstall AG1 to have it again", false), (broken.Line, broken.CanSwitch));
        Assert.Equal(("Installed in AG1 · not given to a model: its folder changed since it was turned on; turn it on again to accept the change", true), (changed.Line, changed.CanSwitch));
        Assert.Equal("From a project's folder · the skill of this name enabled is the one from ag1, in C:\\data\\skills\\release-notes", other.Line);
    }

    [Fact]
    public async Task The_skills_page_switches_exactly_that_skill_from_its_source_and_reads_the_list_again()
    {
        var listed = new SkillListBody([Skill("release-notes", SkillMethods.Disabled, "project")], "C:\\data\\skills");
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(SkillMethods.List, listed)
            .Answer(SkillMethods.Enable, new SkillShowBody(Skill("release-notes", source: "project"), "C:\\ws\\.claude\\skills\\release-notes", [], [])));
        var ui = new InlineUi();
        var page = new SkillsViewModel(new HostSettingsCalls(host.Connection), ui);
        await page.LoadAsync(Ct);

        SkillRow row = ui.Read(() => Assert.Single(page.Skills));
        Assert.True(await page.SwitchAsync(row, on: true, Ct));

        Assert.Equal(new SkillRefBody("release-notes", "project"), Assert.Single(host.Bodies<SkillRefBody>(SkillMethods.Enable)));
        Assert.Equal(2, host.Count(SkillMethods.List));
    }

    private static SkillSummaryBody Skill(string name, string state = SkillMethods.Enabled, string source = "ag1") =>
        new(name, "Does " + name + ".", state, source, ModelInvocable: true, UserInvocable: true);

    private static ConversationTurnBody Turn(TurnId turn, long seq, string prompt, IReadOnlyList<string>? skills) => new(
        turn,
        seq,
        prompt,
        PromptTruncated: false,
        [new ConversationAnswerBody(1, "Done.", TextTruncated: false, string.Empty, ThinkingTruncated: false, [], Ag1.Contracts.Model.StopReason.EndTurn, 10, 5, 200)],
        TurnOutcome.EndTurn,
        seq + 1)
    { Skills = skills };
}
