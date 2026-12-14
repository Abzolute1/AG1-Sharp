using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// Every refusal the desktop shows under the message box or in a notice is plain words with what to do (the owner's dead end of
/// 2026-12-03: "Session ses_01a23be3… is Suspended; it takes no prompt until it is resumed."): one sentence per code the desktop can
/// meet, and for any other the caller's calm sentence and the service's words with ids, codes and state names taken out.
/// </summary>
public sealed class HostRefusalsTests
{
    private const string Session = "ses_01a23be3000000000000000000000abc";
    private const string Operation = "opn_0000000000000000000000000000000f";
    private const string Send = "Your message was not sent.";

    public static TheoryData<string, string, string> Table => new()
    {
        // The owner's own case, from a background service older than the resume on send, and the other states of a session.
        { "AG1-POL-002", $"Session {Session} is Suspended; it takes no prompt until it is resumed.", "This session was paused when the app closed. Open its menu and choose Continue this session, then try again." },
        { "AG1-POL-002", $"Session {Session} is Closed; it takes no prompt until it is resumed.", "This session is closed. Start a new session to keep going." },
        { "AG1-POL-002", $"Session {Session} is closed; its model no longer changes.", "This session is closed. Start a new session to keep going." },
        { "AG1-POL-002", $"Session {Session} is running a turn. Stop it first, then delete the session.", "This session is still working. Stop it first, then try again." },
        { "AG1-POL-003", $"Session {Session} already has a turn in progress.", "This session is still answering an earlier message. Wait for it to finish, or stop it, then send again." },
        { "AG1-JRN-016", $"Session {Session} was deleted. Start a new session to go on.", "This session was deleted. Start a new session to keep going." },
        { "AG1-JRN-016", $"There is no session {Session}.", "This session is no longer there. Start a new session to keep going." },
        { "AG1-GOL-001", "The session already has a goal.", "This session is already working on a goal. Let it finish, or stop it, before starting another." },
        { "AG1-GOL-006", "The budget is spent.", "This session's goal reached a limit of its budget. Add more, or continue without limit, in the goal's panel." },
        { "AG1-IPC-002", "Unknown method prompt.send", "The background service on this PC is older than this window and cannot do this yet. Restart AG1 Sharp to update it." },
        { "AG1-IPC-008", "Too many requests.", "The background service is busy. Try again in a moment." },
        { "AG1-JRN-023", "The journal is read-only: AG1-JRN-012 at 42. Run: ag1s-journal salvage.", "AG1 Sharp found damage in its saved history and keeps it read-only, so nothing new can be saved. The notice at the top of the window says how to repair it." },
        { "AG1-JRN-003", "SQLITE_FULL", "AG1 Sharp could not save to its history on disk. Check that the disk has free space, then try again." },
        { "AG1-CNT-012", "Error 1450.", "Windows has no room for another protected workspace until you sign out or restart. Restart Windows, then try again." },
        { "AG1-GRT-003", $"No grant for {Session}.", "This session's folder is no longer shared with AG1 Sharp. Add the folder again, then start a new session in it." },
        { "AG1-PRV-006", "No provider is configured.", "No model is ready for this session. Choose one under the message box, or set one up in Settings." },
        { "AG1-JRN-005", $"Illegal transition of {Operation}.", "Something went wrong in the background service and nothing changed. Try again; if it keeps happening, restart AG1 Sharp." },

        // Codes without a sentence of their own: the caller's sentence, then the service's words, made fit to show.
        { "AG1-USG-001", "This session has spent $5.00, which reaches its spend limit. To go on, raise or remove the limit under Settings, Usage and cost.", Send + " This session has spent $5.00, which reaches its spend limit. To go on, raise or remove the limit under Settings, Usage and cost." },
        { "AG1-JRN-017", "'big.log' is larger than 4 MB, the most a chat takes as an attached file.", Send + " 'big.log' is larger than 4 MB, the most a chat takes as an attached file." },
        { "AG1-IPC-005", "This Host takes no attached files.", Send + " This background service takes no attached files." },
        { "AG1-JRN-017", $"Operation {Operation} of session {Session} is Active (AG1-JRN-017)", Send + " Operation of this session is open." },
        { "AG1-JRN-016", "There is no file 'C:\\notes\\a.txt' to attach.", Send + " There is no file 'C:\\notes\\a.txt' to attach." },
        { "AG1-POL-002", "Its folder is no longer granted.", Send + " Its folder is no longer granted." },
        { "AG1-TEST-001", string.Empty, Send },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Each_refusal_reads_as_plain_words_with_what_to_do(string code, string message, string expected)
    {
        string shown = HostRefusals.Words(new HostCallException(code, message), Send);

        Assert.Equal(expected, shown);
        Assert.DoesNotContain("ses_", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("opn_", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("AG1-", shown, StringComparison.Ordinal);
        foreach (string state in new[] { "Suspended", "Active", "Closed", "suspended" })
        {
            Assert.DoesNotContain(state, shown, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_connection_that_ended_is_said_as_such_and_a_caller_sentence_gets_its_full_stop()
    {
        Assert.Equal(HostRefusals.Unreachable, HostRefusals.Words(string.Empty, "anything", Send));
        Assert.Equal("The reply was not stopped. Nothing is running.", HostRefusals.Words("AG1-TEST-002", "nothing is running", "The reply was not stopped"));
        Assert.Equal(string.Empty, HostRefusals.Scrub($"  {Session} (AG1-POL-002):  "));
    }
}
