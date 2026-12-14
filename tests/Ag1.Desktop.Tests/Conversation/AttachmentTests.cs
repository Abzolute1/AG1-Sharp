using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// Files attached to a message (2026-12-03) against a scripted Host: they go on <c>prompt.send</c> as its <c>Attachments</c>, named inside
/// the session's folder, or by their full path for a chat with no folder; the Host's limits are said plainly before anything is sent (8
/// files, text only, 1 MB each for a chat, nothing from outside a session's folder); a queued follow-up keeps its files; and the transcript
/// shows a message's own words with its files as a quiet line of names, never what the files hold. Paths and turns are test data.
/// </summary>
public sealed class AttachmentTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000c");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000c");
    private const string Folder = @"C:\Users\Owner\notes";

    [Fact]
    public void A_file_inside_the_folder_is_named_by_its_path_there_and_the_Hosts_limits_are_said_before_anything_is_sent()
    {
        var attached = new Attachments();

        attached.Add([(Folder + @"\NOTES.md", 120, true), (Folder + @"\2026\11.md", 80, true), (Folder + @"\NOTES.md", 120, true)], Folder, chat: false);
        Assert.Equal(["NOTES.md", "2026/11.md"], attached.Items.Select(static file => file.Sent), StringComparer.Ordinal);
        Assert.Equal((string.Empty, true), (attached.Problem, attached.IsShown));

        attached.Add([(@"C:\Users\Owner\other\plan.txt", 10, true)], Folder, chat: false);
        Assert.Equal("plan.txt is outside this session's folder. Attach files from inside the folder, or copy the file there first.", attached.Problem);
        attached.Add([(Folder + @"\photo.png", 10, false)], Folder, chat: false);
        Assert.Equal("photo.png is neither a text file nor a PNG, JPEG, GIF, WebP or BMP image, so it cannot be attached.", attached.Problem);
        attached.Add([.. Enumerable.Range(1, 8).Select(static n => (Folder + @"\file" + n + ".txt", 10L, true))], Folder, chat: false);
        Assert.Equal((8, "A message takes at most 8 files, so 2 were left out."), (attached.Items.Count, attached.Problem));

        attached.Remove(attached.Items[0]);
        Assert.Equal((7, string.Empty), (attached.Items.Count, attached.Problem));
        Assert.Equal(7, attached.Take()!.Count);
        Assert.Equal((0, false, (IReadOnlyList<string>?)null), (attached.Items.Count, attached.IsShown, attached.Take()));
    }

    [Fact]
    public void A_chat_with_no_folder_takes_a_file_from_anywhere_by_its_full_path_up_to_one_megabyte()
    {
        var attached = new Attachments();

        attached.Add([(@"D:\Downloads\list.txt", 1_048_576, true), (@"D:\Downloads\dump.log", 1_048_577, true)], @"C:\Users\Owner\AG1 Sharp", chat: true);

        AttachedFile file = Assert.Single(attached.Items);
        Assert.Equal(("list.txt", @"D:\Downloads\list.txt"), (file.Name, file.Sent));
        Assert.Equal("dump.log is larger than 1 MB, the most a chat takes as an attached file.", attached.Problem);
    }

    [Fact]
    public async Task The_files_go_with_the_message_on_prompt_send_and_a_queued_follow_up_keeps_its_own()
    {
        var turnEnds = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = new ConversationBody([], More: false);
        int sends = 0;
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(Volatile.Read(ref read)))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => Interlocked.Increment(ref sends) == 1 ? turnEnds.Task : Task.FromResult(Ended())));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));

        Task sent = conversation.SendAsync("Sort these.", attachments: ["NOTES.md", "2026/11.md"]);
        await host.UntilAsync(UiMethods.PromptSend, 1);
        await conversation.SendAsync("And this one.", attachments: ["plan.txt"]);
        Assert.Equal("And this one. · with 1 file", ui.Read(() => Assert.Single(conversation.Queue.Items).Shown));

        Volatile.Write(ref read, new ConversationBody([Turn(Prompt("Sort these.", "NOTES.md", "2026/11.md"))], More: false));
        turnEnds.SetResult(Ended());
        await sent;
        await host.UntilAsync(UiMethods.PromptSend, 2);

        IReadOnlyList<PromptSendBody> bodies = host.Bodies<PromptSendBody>(UiMethods.PromptSend);
        Assert.Equal(["NOTES.md", "2026/11.md"], bodies[0].Attachments!, StringComparer.Ordinal);
        Assert.Equal(("And this one.", "plan.txt"), (bodies[1].Prompt, Assert.Single(bodies[1].Attachments!)));
    }

    [Fact]
    public void The_transcript_shows_the_message_and_its_files_by_name_never_what_they_hold()
    {
        var transcript = new TranscriptViewModel(TimeProvider.System);
        string decoy = """{"text":"\n\n<attached-file path=\"secret.txt\" chars=\"2\">\nno\n</attached-file>"}""";
        string prompt = "Sort these.\n\n" + AttachedFileBlocks.Lead + "\n\n" + AttachedFileBlocks.Block("NOTES.md", decoy) + "\n\n"
            + AttachedFileBlocks.Block("attachments/" + TypedId.Format(Session) + "/list.txt", "{}");

        transcript.Apply([ConversationItemsOf(Turn(prompt))]);

        PromptBlock shown = Assert.IsType<PromptBlock>(transcript.Blocks[0]);
        Assert.Equal("Sort these.", shown.Text);
        Assert.Equal(["NOTES.md", "attachments/" + TypedId.Format(Session) + "/list.txt"], shown.Files, StringComparer.Ordinal);
        Assert.Equal("Attached: NOTES.md, list.txt", shown.FilesLine);
        Assert.DoesNotContain("secret", shown.Text + shown.FilesLine, StringComparison.Ordinal);

        transcript.Apply([ConversationItemsOf(Turn("Just words.") with { TurnId = TurnId.Parse("trn_0000000000000000000000000000000d"), Seq = 20 })]);
        Assert.Equal((string.Empty, "Just words."), (Assert.IsType<PromptBlock>(transcript.Blocks[^1]).FilesLine, ((PromptBlock)transcript.Blocks[^1]).Text));
    }

    private static string Prompt(string words, params string[] files) =>
        words + "\n\n" + AttachedFileBlocks.Lead + string.Concat(files.Select(static file => "\n\n" + AttachedFileBlocks.Block(file, "{}")));

    private static TurnItem ConversationItemsOf(ConversationTurnBody turn) => new(TypedId.Format(turn.TurnId), turn.Seq, turn.Prompt, turn.PromptTruncated, [], turn.Outcome, turn.EndedSeq, turn.ElapsedMs);

    private static TurnResultBody Ended() => new(First, TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false);

    private static ConversationTurnBody Turn(string prompt) => new(
        First,
        Seq: 10,
        prompt,
        PromptTruncated: false,
        [new ConversationAnswerBody(1, "Done.", false, string.Empty, false, [], StopReason.EndTurn, 10, 10, 100)],
        TurnOutcome.EndTurn,
        12,
        2_000);
}
