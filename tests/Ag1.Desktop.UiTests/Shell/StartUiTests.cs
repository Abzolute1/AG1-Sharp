using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Conversation;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Images;
using Ag1.Testing;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>
/// The start (2026-12-12) in the real app, unseen, against a scripted Host with a model ready: New session leads to the start with the
/// keyboard in its box and makes no session; the existing model and access pickers are available before a first message; the first send
/// makes the chat and sends the text as its first message. The words are set through the Value pattern and the send button invoked, so
/// no key is pressed.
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
            ServeStart(scene, scripted);
            scripted.Answer<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, _ => new SessionListBody(Volatile.Read(ref created) == 0 ? scene.Sessions() : [.. scene.Sessions(), Chat(scene)]))
                .Answer<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, _ =>
                {
                    Interlocked.Increment(ref created);
                    return Chat(scene);
                })
                .Answer<ModelSetBody, ModelListBody>(UiMethods.ModelSet, _ => BoardScene.Models())
                .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, static _ => new TurnResultBody(TurnId.Parse("trn_0000000000000000000000000000000e"), TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false));
        });
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
        await app.ElementAsync("composer.input", Ct);

        (await app.ElementAsync("sidebar.new-session", Ct)).Invoke();
        Element box = await app.ElementAsync("start.box", Ct);
        await app.Uia.UntilAsync(() => box.HasKeyboardFocus ? app.Window : null, TimeSpan.FromSeconds(30), "the keyboard in the start's box", Ct);
        Assert.False(host.WasCalled(UiMethods.SessionCreate));

        // The start reuses the session composer's menus: a person can choose the default model and access before making any session.
        (await app.ElementAsync("start.model", Ct)).Invoke();
        Element model = await app.ElementAsync("composer.model.qwen", Ct);
        Assert.True(model.Enabled);
        model.Invoke();
        await app.Uia.UntilAsync(() => host.WasCalled(UiMethods.ModelSet) ? app.Window : null, TimeSpan.FromSeconds(30), "the default model saved", Ct);
        ModelSetBody picked = IpcBody.Decode<ModelSetBody>(host.Calls.Last(static call => string.Equals(call.Method, UiMethods.ModelSet, StringComparison.Ordinal)).Body);
        Assert.Equal(("qwen", (SessionId?)null), (picked.Profile, picked.SessionId));
        (await app.ElementAsync("start.access", Ct)).Invoke();
        Element access = await app.ElementAsync("composer.access.standard", Ct);
        Assert.True(access.Enabled);
        // Select the current mode. Leaving the flyout open can hide the send control from UI Automation.
        access.Invoke();
        await app.UntilAsync(static visible => !visible.Any(static item =>
            string.Equals(item.AutomationId, "composer.access.standard", StringComparison.Ordinal)), "the access menu to close", Ct);

        // Sending an untouched start still makes an ordinary no-project chat.
        (await app.ElementAsync("start.box", Ct)).SetValue("Plan the trip to Oslo");
        await app.UntilAsync(static visible => visible.Any(static item => item.Enabled &&
            string.Equals(item.AutomationId, "start.send", StringComparison.Ordinal)), "the first message to be ready", Ct);
        (await app.ElementAsync("start.send", Ct)).Invoke();
        await app.Uia.UntilAsync(() => host.WasCalled(UiMethods.PromptSend) ? app.Window : null, TimeSpan.FromSeconds(30), "the first message sent", Ct);

        Assert.Equal(1, host.Calls.Count(static call => string.Equals(call.Method, UiMethods.SessionCreate, StringComparison.Ordinal)));
        (string Method, JsonElement? Body) sent = host.Calls.First(static call => string.Equals(call.Method, UiMethods.PromptSend, StringComparison.Ordinal));
        PromptSendBody prompt = IpcBody.Decode<PromptSendBody>(sent.Body);
        Assert.Equal((Made, "Plan the trip to Oslo"), (prompt.SessionId, prompt.Prompt));
    }

    [Fact]
    public async Task Choosing_a_project_before_the_first_send_defers_session_creation_until_send()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        SessionInfoBody projectChat = Chat(scene) with { WorkspaceId = scene.Code.WorkspaceId };
        int created = 0;
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            ServeStart(scene, scripted);
            scripted.Answer<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, _ => new SessionListBody(Volatile.Read(ref created) == 0 ? scene.Sessions() : [.. scene.Sessions(), projectChat]))
                .Answer<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, _ =>
                {
                    Interlocked.Increment(ref created);
                    return projectChat;
                })
                .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, static _ => new TurnResultBody(TurnId.Parse("trn_0000000000000000000000000000000e"), TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false));
        });
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
        await app.ElementAsync("composer.input", Ct);
        (await app.ElementAsync("sidebar.new-session", Ct)).Invoke();

        (await app.ElementAsync("start.project", Ct)).Invoke();
        (await app.ElementAsync("composer.folder.choice." + TypedId.Format(scene.Code.WorkspaceId), Ct)).Invoke();
        await app.Uia.UntilAsync(
            () => Element.Find(app.Uia, app.Window, "start.project") is { Name: var name } project && name.StartsWith("Project: ag1", StringComparison.Ordinal) ? project : null,
            TimeSpan.FromSeconds(30),
            "the selected start project",
            Ct);
        Assert.False(host.WasCalled(UiMethods.SessionCreate));

        await app.UntilAsync(static visible => !visible.Any(static item =>
            item.AutomationId.StartsWith("composer.folder.choice.", StringComparison.Ordinal)), "the folder menu to close", Ct);
        (await app.ElementAsync("start.box", Ct)).SetValue("Add the project readme");
        await app.UntilAsync(static visible => visible.Any(static item => item.Enabled &&
            string.Equals(item.AutomationId, "start.send", StringComparison.Ordinal)), "the project message to be ready", Ct);
        (await app.ElementAsync("start.send", Ct)).Invoke();
        await app.Uia.UntilAsync(() => host.WasCalled(UiMethods.PromptSend) ? app.Window : null, TimeSpan.FromSeconds(30), "the project chat's first message", Ct);

        SessionCreateBody create = IpcBody.Decode<SessionCreateBody>(host.Calls.Last(static call => string.Equals(call.Method, UiMethods.SessionCreate, StringComparison.Ordinal)).Body);
        Assert.Equal(scene.Code.WorkspaceId, create.WorkspaceId);
        PromptSendBody prompt = IpcBody.Decode<PromptSendBody>(Assert.Single(host.Calls, static call => string.Equals(call.Method, UiMethods.PromptSend, StringComparison.Ordinal)).Body);
        Assert.Equal((Made, "Add the project readme"), (prompt.SessionId, prompt.Prompt));
    }

    [Theory]
    [InlineData(false, 100)]
    [InlineData(true, 125)]
    [InlineData(true, 150)]
    public async Task An_image_model_uses_the_same_draft_and_plain_follow_ups_in_its_own_chat(bool ready, int scale)
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        byte[] pixels = Enumerable.Repeat((byte)255, 128 * 128 * 4).ToArray();
        byte[] sample = await ImageCodec.EncodeAsync(pixels, 128, 128, "image/png");
        var image = new ImageCanvasBody(128, 128, sample, 128, 128, pixels, false) { SavedTurn = TurnId.Parse("trn_0000000000000000000000000000000f") };
        int made = 0;
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            ServeStart(scene, scripted);
            var setup = new HostSetupBody(ready, ready ? 1 : 0, [], [], false, ready ? "sonnet" : null);
            scripted.Answer(UiMethods.HostStatus, new HostStatusBody("scripted", Environment.ProcessId, IpcProtocol.OwnerRole, 1, 1, 0, Offline: true, Setup: setup));
            scripted.Answer<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, _ => new SessionListBody(Volatile.Read(ref made) == 0 ? [] : [Chat(scene)]))
                .Answer<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, _ =>
                {
                    Interlocked.Increment(ref made);
                    return Chat(scene);
                })
                .Answer<ImageRenderBody, ImageCanvasBody>(ImageMethods.Render, _ => image);
        });
        string preferences = DisplayPreferences.FileIn(host.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(preferences)!);
        await File.WriteAllTextAsync(preferences, string.Create(CultureInfo.InvariantCulture, $"theme=Graphite\nui.scale={scale}\nwindow=20,20,1280,800,False\n"), Ct);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_DESKTOP_PANELS"] = "fresh" };
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, unseen: true, environment, Ct);
        const string description = "A cabin beside a quiet lake";
        if (ready)
        {
            (await app.ElementAsync("start.box", Ct)).SetValue(description);
            await ImageEditorUiTests.LocalAsync(app, "start.model");
        }
        else
        {
            await app.ElementAsync("firstrun.local", Ct);
            await app.ElementAsync("firstrun.provider", Ct);
            (await app.ElementAsync("start.box", Ct)).SetValue(description);
            KeepImage(app, "first-run", scale);
            (await app.ElementAsync("firstrun.images", Ct)).Invoke();
            await app.UntilAsync(static shown => !shown.Any(static e => e.AutomationId is "firstrun.provider"), "the setup choices to move out of the way", Ct);
        }

        await ImageEditorUiTests.ChosenAsync(app, "start.model");
        Assert.Equal(description, (await app.ElementAsync("start.box", Ct)).ValueText);
        Assert.False(host.WasCalled(UiMethods.SessionCreate));
        ImageEditorUiTests.AssertOrdinary(app);
        KeepImage(app, "ready", scale);
        await CheckStartButtonsAsync(app);
        (await app.ElementAsync("start.send", Ct)).Invoke();
        await WaitForRenderAsync(1);
        await ImageEditorUiTests.ChosenAsync(app, "composer.model");
        Assert.Null(Element.Find(app.Uia, app.Window, "start.box"));
        Assert.Equal(string.Empty, (await app.ElementAsync("composer.input", Ct)).ValueText);
        KeepImage(app, "continuation", scale);
        (await app.ElementAsync("composer.input", Ct)).SetValue("No, make their arm robotic");
        (await app.ElementAsync("composer.send", Ct)).Invoke();
        await WaitForRenderAsync(2);
        (await app.ElementAsync("composer.input", Ct)).SetValue("Create a new image of a boat");
        (await app.ElementAsync("composer.send", Ct)).Invoke();
        await WaitForRenderAsync(3);
        Assert.Equal(1, Volatile.Read(ref made));
        ImageRenderBody[] calls = [.. host.Calls.Where(static c => c.Method is ImageMethods.Render).Select(static c => IpcBody.Decode<ImageRenderBody>(c.Body))];
        Assert.Equal(3, calls.Length);
        Assert.Equal(description, calls[0].Prompt);
        Assert.Null(calls[0].Source);
        Assert.Equal(sample, calls[1].Source!.Value.ToArray());
        Assert.Null(calls[2].Source);
        Assert.All(calls, static call => Assert.Equal(Made, call.SessionId));
        Assert.All(calls, static call => Assert.Null(call.Mask));
        Assert.False(host.WasCalled(UiMethods.PromptSend));

        async Task WaitForRenderAsync(int count)
        {
            await app.Uia.UntilAsync(() => host.Calls.Count(static c => c.Method is ImageMethods.Render) == count ? app.Window : null,
                TimeSpan.FromSeconds(30), "an image request", Ct);
            await app.ElementAsync("composer.send", Ct);
            ImageEditorUiTests.AssertOrdinary(app);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task One_desktop_picture_can_be_the_first_message_without_a_special_composer(bool bitmap, bool dedicated)
    {
        const string prompt = "Make me have a flanell outfit, preserve my face and all other features";
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        byte[] pixels = Enumerable.Repeat((byte)255, 128 * 128 * 4).ToArray();
        byte[] photo = await ImageCodec.EncodeAsync(pixels, 128, 128, "image/png");
        var canvas = new ImageCanvasBody(128, 128, photo, 128, 128, pixels, false);
        var turn = TurnId.Parse("trn_0000000000000000000000000000000e");
        int made = 0;
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            ServeStart(scene, scripted);
            var setup = new HostSetupBody(true, 1, [], [], false, "sonnet");
            scripted.Answer(UiMethods.HostStatus, new HostStatusBody("scripted", Environment.ProcessId, IpcProtocol.OwnerRole, 1, 1, 0, Offline: true, Setup: setup));
            scripted.Answer<SessionListRequestBody, SessionListBody>(UiMethods.SessionList, _ => new SessionListBody(Volatile.Read(ref made) == 0 ? [] : [Chat(scene)]))
                .Answer<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, _ =>
                {
                    Interlocked.Increment(ref made);
                    return Chat(scene);
                })
                .Answer<ModelSetBody, ModelListBody>(UiMethods.ModelSet, picked => BoardScene.Models() with { InUse = picked.Profile, Default = picked.Profile })
                .Answer<ImagePrepareBody, ImageCanvasBody>(ImageMethods.Prepare, _ => canvas)
                .Answer<ImageRenderBody, ImageCanvasBody>(ImageMethods.Render, _ => canvas with { SavedTurn = turn })
                .Answer<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, _ => new TurnResultBody(turn, TurnOutcome.EndTurn, 1, "Done.", BlockedOnApproval: false));
        });
        string data = host.DataDirectory;
        string temp = Directory.CreateDirectory(Path.Combine(data, "tmp")).FullName;
        string path = Path.Combine(data, "test-photo.png");
        await File.WriteAllBytesAsync(path, photo, Ct);
        if (bitmap)
        {
            await File.WriteAllTextAsync(Path.Combine(data, "test-bitmap"), "1", Ct);
        }

        string preferences = DisplayPreferences.FileIn(data);
        Directory.CreateDirectory(Path.GetDirectoryName(preferences)!);
        await File.WriteAllTextAsync(preferences, "theme=Graphite\nimages.localChat=True\nwindow=20,20,1280,800,False\n", Ct);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["AG1S_DESKTOP_PANELS"] = "fresh",
            ["AG1S_DESKTOP_PASTE_PROBE"] = "1",
            ["TMP"] = temp,
            ["TEMP"] = temp,
        };
        await using DesktopApp app = await DesktopApp.LaunchAsync(data, unseen: true, environment, Ct);
        await app.ElementAsync("start.attachment.remove", Ct);
        (await app.ElementAsync("start.box", Ct)).SetValue(prompt);
        await app.UntilAsync(static shown => shown.Any(static e => e.AutomationId is "start.send" && e.Enabled), "photo attached", Ct);
        KeepImage(app, bitmap ? "paste" : "photo", 100);
        ImageEditorUiTests.AssertOrdinary(app);
        Assert.False(host.WasCalled(UiMethods.SessionCreate));
        if (dedicated)
        {
            await CheckPhotoAsync(app, sameModel: bitmap);
            Assert.Equal(!bitmap, host.WasCalled(UiMethods.ModelSet));
        }

        (await app.ElementAsync("start.send", Ct)).Invoke();
        string method = dedicated ? ImageMethods.Render : UiMethods.PromptSend;
        await app.Uia.UntilAsync(() => host.WasCalled(method) ? app.Window : null, TimeSpan.FromSeconds(30), "the picture sent", Ct);
        Assert.Equal(1, Volatile.Read(ref made));
        Assert.Equal(photo, await File.ReadAllBytesAsync(path, Ct));
        if (dedicated)
        {
            ImageRenderBody request = IpcBody.Decode<ImageRenderBody>(Assert.Single(host.Calls, static c => c.Method is ImageMethods.Render).Body);
            Assert.Equal(prompt, request.Prompt);
            Assert.Equal(photo, request.Source!.Value.ToArray());
            Assert.Null(request.Mask);
            Assert.False(host.WasCalled(UiMethods.PromptSend));
        }
        else
        {
            PromptSendBody request = IpcBody.Decode<PromptSendBody>(Assert.Single(host.Calls, static c => c.Method is UiMethods.PromptSend).Body);
            Assert.Equal((Made, prompt, 7860), (request.SessionId, request.Prompt, request.Images?.LocalPort));
            string sent = Assert.Single(request.Attachments!);
            Assert.Equal(!bitmap, string.Equals(sent, path, StringComparison.OrdinalIgnoreCase));
            Assert.True(File.Exists(sent));
            Assert.False(host.WasCalled(ImageMethods.Render));
        }
    }

    private static async Task CheckPhotoAsync(DesktopApp app, bool sameModel)
    {
        await ImageEditorUiTests.LocalAsync(app, "start.model");
        await app.UntilAsync(static shown => shown.All(static e => e.AutomationId is not "start.attachment.remove")
            && shown.Any(static e => e.AutomationId is "start.send" && e.Enabled), "picture ready for local editing", Ct);
        await app.ElementAsync("image.remove", Ct);
        Assert.Null(Element.Find(app.Uia, app.Window, "image.save"));
        Assert.Null(Element.Find(app.Uia, app.Window, "image.attach"));
        Assert.Null(Element.Find(app.Uia, app.Window, "image.radius"));
        KeepImage(app, "photo-local", 100);

        // A model choice must never consume the photo or send it, even when switching back.
        (await app.ElementAsync("start.model", Ct)).Invoke();
        (await app.ElementAsync(sameModel ? "composer.model.qwen" : "composer.model.sonnet", Ct)).Invoke();
        await app.ElementAsync("start.attachment.remove", Ct);
        await app.UntilAsync(static shown => shown.All(static e => e.AutomationId is not "image.remove"), "back to chat with the same picture", Ct);
        await ImageEditorUiTests.LocalAsync(app, "start.model");
        await app.ElementAsync("image.remove", Ct);
        await app.UntilAsync(static shown => shown.Any(static e => e.AutomationId is "start.send" && e.Enabled), "sending after a model change", Ct);
    }

    private static async Task CheckStartButtonsAsync(DesktopApp app)
    {
        var plus = (await app.ElementAsync("start.attach", Ct)).Native.CurrentBoundingRectangle;
        var access = (await app.ElementAsync("start.access", Ct)).Native.CurrentBoundingRectangle;
        var model = (await app.ElementAsync("start.model", Ct)).Native.CurrentBoundingRectangle;
        var send = (await app.ElementAsync("start.send", Ct)).Native.CurrentBoundingRectangle;
        Assert.True(plus.right <= access.left && access.right <= model.left && model.right <= send.left);
    }

    private static void KeepImage(DesktopApp app, string state, int scale)
    {
        string folder = Path.Combine(RepositoryPaths.Root, "artifacts", "chat-image");
        Directory.CreateDirectory(folder);
        string name = string.Create(CultureInfo.InvariantCulture, $"{state}-{scale}.png");
        WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(240)).Save(Path.Combine(folder, name));
    }

    private static void ServeStart(BoardScene scene, ScriptedHost scripted)
    {
        scene.Serve(scripted);
        // Only the existing notes session has a live turn. If the new chat gets that turn while
        // its composer opens, the first message is correctly queued instead of sent.
        scripted.Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, request =>
            new ConversationBody(request.SessionId == scene.Tidy ? [scene.TidyTurn()] : [], More: false));
    }

    private static SessionInfoBody Chat(BoardScene scene) => new(Made, scene.Notes.WorkspaceId, "active", false, Run: SessionRunStates.Idle);
}
