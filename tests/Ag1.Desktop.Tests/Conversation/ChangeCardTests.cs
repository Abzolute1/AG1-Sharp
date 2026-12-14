using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The per-turn change card (plan revision 81, design notes C26): what <c>conversation.read</c> derived
/// from a real Host's receipts, and its words.
/// </summary>
public sealed class ChangeCardTests
{
    private const int TestTimeoutMs = 120_000;

    [Fact(Timeout = TestTimeoutMs)]
    public async Task A_turn_that_wrote_a_file_and_ran_a_command_shows_its_card_from_the_host()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        await owner.SetModeAsync("autonomous");
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(
                ("c1", "write", """{"path":"docs/notes.md","content":"# Notes\n\n- one\n","expectedSha256":"absent"}"""),
                ("c2", "shell", """{"command":"Set-Content -LiteralPath made.txt -Value x"}""")),
            ModelScript.Say("Written.")));
        await owner.PromptAsync(session.SessionId, "Write the notes.");
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), new InlineUi(), "test-desktop");
        await shell.ConnectAsync(startHost: false, TestContext.Current.CancellationToken);
        await InlineUi.UntilAsync(shell, static view => view.Sessions.Count > 0, TestContext.Current.CancellationToken);

        shell.SelectedSession = shell.Sessions.Single(row => string.Equals(row.SessionId, TypedId.Format(session.SessionId), StringComparison.Ordinal));
        ConversationViewModel conversation = shell.Conversation!;
        await InlineUi.UntilAsync(conversation, static view => view.Turns.Count == 1, TestContext.Current.CancellationToken);

        TurnItem turn = conversation.Turns[0];
        ChangeRow row = Assert.Single(turn.ChangeRows);
        Assert.Equal(("docs/notes.md", "Created", "+3 −0"), (row.Path, row.KindWord, row.Lines));
        Assert.Equal((true, "Changed 1 file · +3 −0", true, false), (turn.HasCard, turn.CardSummary, turn.HasCommandsNote, turn.HasMoreNote));
        Assert.Equal("1 command also ran in the workspace; what it changed is not listed here.", turn.CommandsNote);
        Assert.StartsWith("conversation.changes.trn_", turn.CardId, StringComparison.Ordinal);
    }

    [Fact]
    public void The_cards_words_follow_what_the_host_derived()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            ChangeRow edited = new("a.cs", ChangeKinds.Modified, 3, 12, 1);
            ChangeRow restored = new("b.cs", ChangeKinds.Uncertain, 1, null, null);
            Assert.Equal(("Edited", "+12 −1", "changed 3 times", true), (edited.KindWord, edited.Lines, edited.Times, edited.HasTimes));
            Assert.Equal("Edited a.cs, 12 lines added, 1 removed, changed 3 times", edited.AccessibleName);
            Assert.Equal(("May have changed", string.Empty, string.Empty, false, true), (restored.KindWord, restored.Lines, restored.Times, restored.HasTimes, restored.IsUncertain));
            Assert.Equal("May have changed b.cs", restored.AccessibleName);
            Assert.Equal("Created x, 1 line added, 0 removed", new ChangeRow("x", ChangeKinds.Created, 1, 1, 0).AccessibleName);
            Assert.Equal(("Deleted", "Back as it was", false), (new ChangeRow("x", ChangeKinds.Deleted, 1, 0, 2).KindWord, new ChangeRow("x", ChangeKinds.Unchanged, 2, 1, 1).KindWord, edited.IsUncertain));

            Assert.Equal("Changed 1 file · +12 −1", ChangeText.Summary([edited], 0, 0));
            Assert.Equal("Changed 2 files", ChangeText.Summary([edited, restored], 0, 2));
            Assert.Equal("Changed 4 files", ChangeText.Summary([edited], 3, 0));
            Assert.Equal(("Ran 1 command in the workspace", "Ran 2 commands in the workspace", string.Empty), (ChangeText.Summary([], 0, 1), ChangeText.Summary([], 0, 2), ChangeText.Summary([], 0, 0)));

            Assert.Equal(string.Empty, ChangeText.CommandsNote(3, 0));
            Assert.Equal("What a command changes is not tracked, so no file is listed.", ChangeText.CommandsNote(0, 2));
            Assert.Equal("1 command also ran in the workspace; what it changed is not listed here.", ChangeText.CommandsNote(1, 1));
            Assert.Equal("2 commands also ran in the workspace; what they changed is not listed here.", ChangeText.CommandsNote(1, 2));
            Assert.Equal((string.Empty, "And 1 more file.", "And 7 more files."), (ChangeText.MoreNote(0), ChangeText.MoreNote(1), ChangeText.MoreNote(7)));

            var commandsOnly = new TurnItem("trn_a", 1, "p", false, [], TurnOutcome.EndTurn, 2, Commands: 1);
            var none = new TurnItem("trn_b", 1, "p", false, [], TurnOutcome.EndTurn, 2);
            var more = new TurnItem("trn_c", 1, "p", false, [], TurnOutcome.EndTurn, 2, Changes: [edited], MoreChanges: 2);
            Assert.Equal((true, true, false), (commandsOnly.HasCard, commandsOnly.HasCommandsNote, commandsOnly.HasMoreNote));
            Assert.Equal((false, 0), (none.HasCard, none.ChangeRows.Count));
            Assert.Equal((true, true, "Changed 3 files"), (more.HasCard, more.HasMoreNote, more.CardSummary));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
