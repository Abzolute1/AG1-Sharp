using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Goals;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// A long paste as a document on the message (the owner, 2026-12-05; row D-P8-120): a paste over 20 lines or 2,000 characters joins the
/// attached row as "Pasted text", "Pasted text 2", … with its size, never counted as a file; it is sent inside the message after the typed
/// words, a blank line apart, in a plain chat, a plan and a goal alike, never as an attached file; the transcript folds it back behind a
/// quiet row while the desktop keeps it, and shows it as words once it does not; it is kept only as a text file in the pasted folder,
/// removed with its document or a day later. Texts, paths and turns are test data.
/// </summary>
public sealed class PastedTextTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000e");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000e");

    private static string Lines(int count) => string.Join("\n", Enumerable.Range(1, count).Select(static n => "line " + n));

    [Fact]
    public void A_paste_over_twenty_lines_or_two_thousand_characters_is_a_document_and_a_shorter_one_is_typed()
    {
        Assert.False(PastedText.IsLong(Lines(20)));
        Assert.True(PastedText.IsLong(Lines(21)));
        Assert.False(PastedText.IsLong(new string('a', PastedText.MostChars)));
        Assert.True(PastedText.IsLong(new string('a', PastedText.MostChars + 1)));

        // Windows' line breaks count once, and blank lines around it do not count at all.
        Assert.False(PastedText.IsLong("\r\n\r\n" + Lines(20).Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n\r\n   "));
        Assert.Equal("  indented\nnext", PastedText.Normalize("\r\n\r\n  indented\r\nnext\r\n\r\n"));
        Assert.Equal(("240 lines", "2,001 characters"), (PastedText.Size(Lines(240)), PastedText.Size(new string('a', 2_001))));
    }

    [Fact]
    public void Several_pastes_are_named_in_turn_with_their_size_and_none_is_a_file()
    {
        var attached = new Attachments();
        AttachedFile one = attached.Paste(Lines(240), @"C:\Temp\AG1 Sharp\pasted\Pasted text 1.txt");
        attached.Paste(Lines(30), @"C:\Temp\AG1 Sharp\pasted\Pasted text 2.txt");
        attached.Paste(Lines(25), @"C:\Temp\AG1 Sharp\pasted\Pasted text 3.txt");

        Assert.Equal(["Pasted text", "Pasted text 2", "Pasted text 3"], attached.Items.Select(static item => item.Name), StringComparer.Ordinal);
        Assert.Equal(("240 lines", "Pasted text, 240 lines", "Remove Pasted text from the message"), (one.Detail, one.AccessibleName, one.RemoveName));
        Assert.Equal((false, true, 3), (attached.HasFiles, attached.IsShown, attached.PastedItems.Count));

        // × takes one off; the next paste takes the first name free again.
        attached.Remove(attached.Items[1]);
        Assert.Equal("Pasted text 2", attached.Paste(Lines(22), @"C:\Temp\AG1 Sharp\pasted\Pasted text 4.txt").Name);

        // Eight files still fit beside the pastes.
        attached.Add([.. Enumerable.Range(1, 8).Select(static n => (@"C:\Users\Owner\notes\file" + n + ".txt", 10L, true))], @"C:\Users\Owner\notes", chat: false);
        Assert.Equal((11, string.Empty, true), (attached.Items.Count, attached.Problem, attached.HasFiles));
        Assert.Equal(8, attached.Take()!.Count);
        Assert.Equal((0, false), (attached.Items.Count, attached.IsShown));
    }

    [Fact]
    public void A_message_with_only_pastes_names_no_file_and_a_message_that_could_not_leave_gets_them_back()
    {
        var attached = new Attachments();
        attached.Paste(Lines(30), "a.txt");
        IReadOnlyList<AttachedFile> pasted = attached.PastedItems;

        Assert.Null(attached.Take());
        attached.Paste(Lines(21), "b.txt");
        attached.Restore(pasted);
        Assert.Equal(["Pasted text", "Pasted text"], attached.Items.Select(static item => item.Name), StringComparer.Ordinal);
        Assert.Equal(["a.txt", "b.txt"], attached.Items.Select(static item => item.FullPath), StringComparer.Ordinal);
    }

    [Fact]
    public async Task In_a_plain_chat_the_pastes_go_inside_the_message_after_the_typed_words_and_no_file_is_sent()
    {
        var attached = new Attachments();
        attached.Paste(Lines(30), "a.txt");
        attached.Paste(Lines(25), "b.txt");
        attached.Add([(@"C:\Users\Owner\notes\NOTES.md", 10, true)], @"C:\Users\Owner\notes", chat: false);
        string prompt = attached.MessageWith("  Compare these two logs.\r");

        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(new ConversationBody([], More: false)))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => Task.FromResult(Ended())));
        await using var conversation = new ConversationViewModel(host.Connection, new InlineUi(), TypedId.Format(Session));
        await conversation.SendAsync(prompt, attachments: attached.Take());

        PromptSendBody sent = Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal("Compare these two logs.\n\n" + Lines(30) + "\n\n" + Lines(25), sent.Prompt);
        Assert.Equal(["NOTES.md"], sent.Attachments!, StringComparer.Ordinal);
        Assert.Equal(Lines(30), PastedText.Message(" \r", [Lines(30)]));
    }

    [Fact]
    public async Task For_a_goal_and_a_plan_the_pastes_are_part_of_the_objective_and_nothing_refuses_them()
    {
        var attached = new Attachments();
        attached.Paste(Lines(40), "a.txt");
        Assert.False(attached.HasFiles);
        string objective = attached.MessageWith("Fix what this log shows.");

        GoalStartBody goal = await StartedAsync(conversation => conversation.SendAsync(objective, goal: new GoalRequest([], null)));
        GoalStartBody plan = await StartedAsync(conversation => conversation.SendAsync(objective, planFirst: true));

        Assert.Equal(("Fix what this log shows.\n\n" + Lines(40), GoalModes.Direct), (goal.Objective, goal.Mode));
        Assert.Equal(("Fix what this log shows.\n\n" + Lines(40), GoalModes.PlanFirst), (plan.Objective, plan.Mode));
    }

    private static async Task<GoalStartBody> StartedAsync(Func<ConversationViewModel, Task> send)
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(new ConversationBody([], More: false)))
            .Answer<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, _ => Task.FromResult(Ended())));
        await using var conversation = new ConversationViewModel(host.Connection, new InlineUi(), TypedId.Format(Session));
        await send(conversation);
        return Assert.Single(host.Bodies<GoalStartBody>(UiMethods.GoalStart));
    }

    [Fact]
    public void The_owners_message_shows_its_typed_words_and_each_paste_as_a_quiet_row_while_the_desktop_keeps_it()
    {
        string log = "  2026-12-05 boot\n" + Lines(39);
        string config = Lines(25);
        var prompt = new PromptBlock(TypedId.Format(First));

        prompt.Show("Compare these.\r\n\n" + log + "\n\n" + config, cut: false, reader: null, [config, log]);
        Assert.Equal("Compare these.", prompt.Text);
        Assert.Equal([new PastedPiece("Pasted text", log), new PastedPiece("Pasted text 2", config)], prompt.Pasted);
        Assert.Equal(("40 lines", "Pasted text, 40 lines. Open to read it"), (prompt.Pasted[0].Size, prompt.Pasted[0].AccessibleName));

        // A goal's statement carries it inside; with no words typed, the objective is the paste, its first indent trimmed by the Host. The Kernel's "Mode: direct." is not the owner's and is left out (GoalStatement).
        prompt.Show("Goal: Fix it.\n\n" + log + "\nMode: direct.\n", cut: false, reader: null, [log]);
        Assert.Equal(("Goal: Fix it.", 1), (prompt.Text, prompt.Pasted.Count));
        prompt.Show("Goal: " + log.TrimStart() + "\nMode: plan first.\n", cut: false, reader: null, [log]);
        Assert.Equal(("Goal: \nMode: plan first.", log.TrimStart()), (prompt.Text, Assert.Single(prompt.Pasted).Text));

        // Once the desktop no longer keeps it, or it was typed in the middle of a line, it is the message's words.
        prompt.Show("Compare these.\n\n" + log, cut: false, reader: null, []);
        Assert.Equal(("Compare these.\n\n" + log, 0), (prompt.Text, prompt.Pasted.Count));
        prompt.Show("See:" + config + " above", cut: false, reader: null, [config]);
        Assert.Empty(prompt.Pasted);
    }

    [Fact]
    public void A_paste_is_kept_only_in_the_pasted_folder_removed_with_its_document_or_a_day_later()
    {
        string folder = Path.Combine(Directory.CreateTempSubdirectory("ag1s-pasted-").FullName, "pasted");
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero));
        try
        {
            var store = new PastedTexts(folder, time);
            string kept = store.Keep(Lines(30));
            string removed = store.Keep(Lines(31));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
            Assert.StartsWith("Pasted text 2026-12-05 ", Path.GetFileName(kept), StringComparison.Ordinal);
            Assert.Equal(Lines(30), File.ReadAllText(kept));

            store.Forget(removed);
            File.SetLastWriteTimeUtc(kept, time.GetUtcNow().UtcDateTime);
            Assert.Equal([kept], Directory.GetFiles(folder), StringComparer.OrdinalIgnoreCase);
            Assert.Equal([Lines(30)], new PastedTexts(folder, time).Known, StringComparer.Ordinal);

            // A day later it is gone, as a pasted picture is, and no longer folded.
            time.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
            store.RemoveOld();
            Assert.Empty(Directory.GetFiles(folder));
            Assert.Empty(store.Known);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
        }
    }

    private static TurnResultBody Ended() => new(First, TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false);
}
