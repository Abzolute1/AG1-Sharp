using System.ComponentModel;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The start's chat through the shell (2026-12-12), against a Host of the test's own: nothing reaches the Host before a send; a send
/// makes the chat, in the carried folder or the one chosen for new sessions, and sends the text as its first message through the real
/// conversation; a chat that is not made keeps the text in the start's box; a message the chat does not take is given back with the
/// chat's own words of why; and a second Enter while the first send is under way makes no second chat. The shell is a stand-in that makes
/// the chat with <c>session.create</c> and opens its conversation, as New session does.
/// </summary>
public sealed class ShellChatOpeningTests
{
    private static readonly SessionId Made = SessionId.Parse("ses_0000000000000000000000000000000e");
    private static readonly WorkspaceId Notes = WorkspaceId.Parse("wsp_0000000000000000000000000000000e");
    private static readonly WorkspaceId Chosen = WorkspaceId.Parse("wsp_0000000000000000000000000000000f");
    private static readonly TurnId Turn = TurnId.Parse("trn_0000000000000000000000000000000e");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Nothing_reaches_the_Host_before_a_send_and_a_send_makes_the_chat_and_sends_the_text_as_its_first_message()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => Answers(script, prompt: static _ => Task.FromResult(Ended())));
        var ui = new InlineUi();
        await using var shell = new StandIn(host.Connection, ui);
        var start = new ChatStart(new ShellChatOpening(shell, static _ => Task.FromResult<string?>(null)), ui, greetingFile: null);

        start.Show("sonnet", sessions: 0, workspaceId: null);
        start.Text = "Plan the trip to Oslo";
        Assert.Equal(0, host.Count(UiMethods.SessionCreate) + host.Count(UiMethods.PromptSend));

        await start.SendAsync(Ct);

        Assert.Null(Assert.Single(host.Bodies<SessionCreateBody>(UiMethods.SessionCreate)).WorkspaceId);
        PromptSendBody sent = Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal((Made, "Plan the trip to Oslo"), (sent.SessionId, sent.Prompt));
        Assert.Equal(string.Empty, start.Text);
        Assert.False(start.IsShown);
    }

    [Fact]
    public async Task A_carried_folder_is_used_and_with_none_the_folder_chosen_for_new_sessions()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => Answers(script, prompt: static _ => Task.FromResult(Ended())));
        var ui = new InlineUi();
        await using var shell = new StandIn(host.Connection, ui);
        var start = new ChatStart(new ShellChatOpening(shell, static _ => Task.FromResult<string?>(TypedId.Format(Chosen))), ui, greetingFile: null);

        start.Show("sonnet", sessions: 0, workspaceId: TypedId.Format(Notes), folderName: "notes");
        Assert.Equal("In notes", start.Place);
        start.Text = "Tidy the notes.";
        await start.SendAsync(Ct);

        start.Show("sonnet", sessions: 1, workspaceId: null);
        Assert.Null(start.Place);
        start.Text = "And a chat.";
        await start.SendAsync(Ct);

        Assert.Equal([Notes, Chosen], host.Bodies<SessionCreateBody>(UiMethods.SessionCreate).Select(static body => body.WorkspaceId!.Value));
    }

    [Fact]
    public async Task A_chat_the_Host_does_not_make_keeps_the_text_in_the_box_and_says_why()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static _ => { });
        var ui = new InlineUi();
        await using var shell = new StandIn(host.Connection, ui);
        var start = new ChatStart(new ShellChatOpening(shell, static _ => Task.FromResult<string?>(null)), ui, greetingFile: null);
        start.Show("sonnet", sessions: 0, workspaceId: null);
        start.Text = "Plan the trip to Oslo";

        await start.SendAsync(Ct);

        Assert.Equal("Plan the trip to Oslo", start.Text);
        Assert.Equal(StandIn.Refused, start.Notice);
        Assert.True(start.IsShown);
        Assert.Equal(0, host.Count(UiMethods.PromptSend));
    }

    [Fact]
    public async Task A_message_the_made_chat_does_not_take_is_given_back_and_the_chat_says_why()
    {
        // The chat is made; prompt.send has no answer, so the Host refuses it.
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => Answers(script, prompt: null));
        var ui = new InlineUi();
        await using var shell = new StandIn(host.Connection, ui);
        var start = new ChatStart(new ShellChatOpening(shell, static _ => Task.FromResult<string?>(null)), ui, greetingFile: null);
        (string SessionId, string Text)? returned = null;
        start.Returned += (_, words) => returned = (words.SessionId, words.Text);
        start.Show("sonnet", sessions: 0, workspaceId: null);
        start.Text = "Plan the trip to Oslo";

        await start.SendAsync(Ct);

        Assert.Equal((TypedId.Format(Made), "Plan the trip to Oslo"), returned);
        Assert.NotNull(ui.Read(() => shell.Conversation!.Notice));
        Assert.Equal(1, host.Count(UiMethods.PromptSend));

        // Its bubble, shown as the chat opened, is taken back: the words are the composer's again.
        Assert.Empty(ui.Read(() => shell.Conversation!.Transcript.Blocks.OfType<PromptBlock>().ToList()));
    }

    [Fact]
    public async Task The_chat_opens_with_the_owners_bubble_in_it_before_the_Host_has_taken_the_message()
    {
        var turnEnds = new TaskCompletionSource<TurnResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => Answers(script, prompt: _ => turnEnds.Task));
        var ui = new InlineUi();
        await using var shell = new StandIn(host.Connection, ui);
        var start = new ChatStart(new ShellChatOpening(shell, static _ => Task.FromResult<string?>(null)), ui, greetingFile: null);
        start.Show("sonnet", sessions: 0, workspaceId: null);
        start.Text = "Plan the trip to Oslo";

        Task sending = start.SendAsync(Ct);
        await host.UntilAsync(UiMethods.PromptSend, 1);

        PromptBlock bubble = Assert.IsType<PromptBlock>(Assert.Single(ui.Read(() => shell.Conversation!.Transcript.Blocks.ToList())));
        Assert.Equal(("Plan the trip to Oslo", false), (bubble.Text, sending.IsCompleted));
        turnEnds.SetResult(Ended());
        await sending;
    }

    [Fact]
    public async Task A_second_Enter_while_the_chat_is_being_made_makes_no_second_chat()
    {
        var made = new TaskCompletionSource<SessionInfoBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, _ => made.Task)
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, static _ => Task.FromResult(new ConversationBody([], More: false)))
            .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, static _ => Task.FromResult(Ended())));
        var ui = new InlineUi();
        await using var shell = new StandIn(host.Connection, ui);
        var start = new ChatStart(new ShellChatOpening(shell, static _ => Task.FromResult<string?>(null)), ui, greetingFile: null);
        start.Show("sonnet", sessions: 0, workspaceId: null);
        start.Text = "Plan the trip to Oslo";

        Task first = start.SendAsync(Ct);
        await host.UntilAsync(UiMethods.SessionCreate, 1);
        await start.SendAsync(Ct);
        start.Text = "Another draft";
        made.SetResult(Info(null));
        await first;

        Assert.Equal("Another draft", start.Text);

        Assert.Equal(1, host.Count(UiMethods.SessionCreate));
        Assert.Equal(1, host.Count(UiMethods.PromptSend));
    }

    [Theory]
    [InlineData("Create an image of a cow with cloud wings", true)]
    [InlineData("An illustration of a cow might help", true)]
    [InlineData("What does image generation cost?", false)]
    [InlineData("Write a prompt to generate an image of a cow", false)]
    [InlineData("Just say hello", false)]
    public async Task Image_tools_apply_to_the_first_ordinary_message_only_when_relevant(string words, bool enabled)
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => Answers(script, prompt: static _ => Task.FromResult(Ended())));
        var ui = new InlineUi();
        await using var shell = new StandIn(host.Connection, ui);
        var permission = new Contracts.Model.ImageTool(768, 512, 45789);
        var opening = new ShellChatOpening(shell, static _ => Task.FromResult<string?>(null), () => permission);
        var start = new ChatStart(opening, ui, greetingFile: null);
        start.Show("chat", sessions: 0, workspaceId: null);
        start.Text = words;
        await start.SendAsync(Ct);
        PromptSendBody sent = Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal(words, sent.Prompt);
        Assert.Equal(enabled ? permission : null, sent.Images);
    }

    [Theory]
    [InlineData("Make me have a flanell outfit, preserve my face and all other features", true)]
    [InlineData("No, make their arm robotic", true)]
    [InlineData("What is the person wearing?", false)]
    public async Task The_first_picture_is_a_normal_attachment_and_only_an_edit_can_render(string words, bool edit)
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => Answers(script, prompt: static _ => Task.FromResult(Ended())));
        var ui = new InlineUi();
        await using var shell = new StandIn(host.Connection, ui);
        var opening = new ShellChatOpening(shell, static _ => Task.FromResult<string?>(null), static () => new Contracts.Model.ImageTool(512, 512, LocalPort: 7860));
        var start = new ChatStart(opening, ui, greetingFile: null);
        start.Show("chat", sessions: 0, workspaceId: null);
        start.Picture = "portrait.png";
        start.Text = words;
        Assert.Equal(0, host.Count(UiMethods.SessionCreate) + host.Count(UiMethods.PromptSend));
        await start.SendAsync(Ct);
        var sent = Assert.Single(host.Bodies<PromptSendBody>(UiMethods.PromptSend));
        Assert.Equal("portrait.png", Assert.Single(sent.Attachments!));
        Assert.Equal(words, sent.Prompt);
        Assert.Equal(edit, sent.Images is not null);
        Assert.Null(sent.Images?.Source);
        Assert.Null(start.Picture);
    }

    private static void Answers(ScriptedConnection script, Func<PromptSendBody, Task<TurnResultBody>>? prompt)
    {
        script.Answer<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, static body => Task.FromResult(Info(body.WorkspaceId)))
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, static _ => Task.FromResult(new ConversationBody([], More: false)));
        if (prompt is not null)
        {
            script.Answer(UiMethods.PromptSend, prompt);
        }
    }

    private static SessionInfoBody Info(WorkspaceId? workspace) => new(Made, workspace ?? Notes, "active", Tainted: false);

    private static TurnResultBody Ended() => new(Turn, TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false);

    /// <summary>The shell's part, as <see cref="ShellViewModel"/> plays it: <c>session.create</c>, then the chat selected and its conversation opened.</summary>
    private sealed class StandIn(HostConnection connection, InlineUi ui) : IChatShell, IAsyncDisposable
    {
        public const string Refused = "The session could not be started.";

        public event PropertyChangedEventHandler? PropertyChanged;

        public string? Notice { get; private set; }

        public ConversationViewModel? Conversation { get; private set; }

        public SessionItem? SelectedSession { get; private set; }

        public async Task<string?> NewSessionAsync(string? workspaceId, CancellationToken cancellationToken)
        {
            SessionInfoBody created;
            try
            {
                created = await connection.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspaceId is null ? null : WorkspaceId.Parse(workspaceId)), cancellationToken);
            }
            catch (HostCallException)
            {
                Notice = Refused;
                return null;
            }

            string id = TypedId.Format(created.SessionId);
            ui.Post(() =>
            {
                Conversation = new ConversationViewModel(connection, ui, id);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Conversation)));
                SelectedSession = new SessionItem(id, TypedId.Format(created.WorkspaceId), "active", false, null, "idle");
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedSession)));
            });
            return id;
        }

        public async ValueTask DisposeAsync()
        {
            if (Conversation is { } conversation)
            {
                await conversation.DisposeAsync();
            }
        }
    }
}
