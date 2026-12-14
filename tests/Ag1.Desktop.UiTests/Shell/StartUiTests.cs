using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>
/// The start (2026-12-12) in the real app, unseen, against a scripted Host with a model ready: New session leads to the start with the
/// keyboard in its box and makes no session; the first send makes the chat and sends the text as its first message. The words are set
/// through the Value pattern and the send button invoked, so no key is pressed.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class StartUiTests
{
    private static readonly SessionId Made = SessionId.Parse("ses_0000000000000000000000000000000e");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task New_session_leads_to_the_start_and_the_first_send_makes_the_chat_and_sends_the_text()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        int created = 0;
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, _ => new SessionListBody(Volatile.Read(ref created) == 0 ? scene.Sessions() : [.. scene.Sessions(), Chat(scene)]))
                .Answer<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, _ =>
                {
                    Interlocked.Increment(ref created);
                    return Chat(scene);
                })
                .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, static _ => new TurnResultBody(TurnId.Parse("trn_0000000000000000000000000000000e"), TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false));
        });
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
        await app.ElementAsync("composer.input", Ct);

        (await app.ElementAsync("sidebar.new-session", Ct)).Invoke();
        Element box = await app.ElementAsync("start.box", Ct);
        await app.Uia.UntilAsync(() => box.HasKeyboardFocus ? app.Window : null, TimeSpan.FromSeconds(30), "the keyboard in the start's box", Ct);
        Assert.False(host.WasCalled(UiMethods.SessionCreate));

        box.SetValue("Plan the trip to Oslo");
        (await app.ElementAsync("start.send", Ct)).Invoke();
        await app.Uia.UntilAsync(() => host.WasCalled(UiMethods.PromptSend) ? app.Window : null, TimeSpan.FromSeconds(30), "the first message sent", Ct);

        Assert.Equal(1, host.Calls.Count(static call => string.Equals(call.Method, UiMethods.SessionCreate, StringComparison.Ordinal)));
        (string Method, JsonElement? Body) sent = host.Calls.First(static call => string.Equals(call.Method, UiMethods.PromptSend, StringComparison.Ordinal));
        PromptSendBody prompt = IpcBody.Decode<PromptSendBody>(sent.Body);
        Assert.Equal((Made, "Plan the trip to Oslo"), (prompt.SessionId, prompt.Prompt));
    }

    private static SessionInfoBody Chat(BoardScene scene) => new(Made, scene.Notes.WorkspaceId, "active", false, Run: SessionRunStates.Idle);
}
