using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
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
    public async Task Image_mode_uses_the_same_draft_and_the_first_send_opens_its_own_chat(bool ready, int scale)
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
            (await app.ElementAsync("start.images", Ct)).Invoke();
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

        await app.ElementAsync("image.tools", Ct);
        await app.ElementAsync("image.send", Ct);
        Assert.Equal(description, (await app.ElementAsync("start.box", Ct)).ValueText);
        Assert.Null(Element.Find(app.Uia, app.Window, "start.model"));
        Assert.Null(Element.Find(app.Uia, app.Window, "image.prompt"));
        Assert.False(host.WasCalled(UiMethods.SessionCreate));
        KeepImage(app, "ready", scale);
        (await app.ElementAsync("image.options", Ct)).Invoke();
        await app.ElementAsync("image.port", Ct);
        KeepImage(app, "options", scale);
        await CheckOptionsAsync(app);
        (await app.ElementAsync("image.options", Ct)).Invoke();
        (await app.ElementAsync("image.send", Ct)).Invoke();
        await app.ElementAsync("image.expand", Ct);
        KeepImage(app, "edit", scale);
        Element? input = Element.Find(app.Uia, app.Window, "composer.input");
        string? inputText = input?.ValueText;
        string? message = input is null ? DescribeInputs(app) : null;
        Assert.Equal(1, Volatile.Read(ref made));
        ImageRenderBody call = IpcBody.Decode<ImageRenderBody>(Assert.Single(host.Calls, static c => string.Equals(c.Method, ImageMethods.Render, StringComparison.Ordinal)).Body);
        Assert.Equal(Made, call.SessionId);
        Assert.Equal(description, call.Prompt);
        Assert.False(host.WasCalled(UiMethods.PromptSend));
        Assert.Null(Element.Find(app.Uia, app.Window, "start.box"));
        await CheckBrushAsync(app, scale);
        Assert.True(input is not null, message);
        Assert.Equal(string.Empty, inputText);
        await app.ElementAsync("composer.input", Ct);
    }

    private static async Task CheckBrushAsync(DesktopApp app, int scale)
    {
        (await app.ElementAsync("image.expand", Ct)).Invoke();
        await app.ElementAsync("image.canvas", Ct);
        await app.ElementAsync("image.radius", Ct);
        await app.ElementAsync("image.erase", Ct);
        KeepImage(app, "brush", scale);
        (await app.ElementAsync("image.close", Ct)).Invoke();
        await app.ElementAsync("composer.send", Ct);
    }

    private static string DescribeInputs(DesktopApp app)
    {
        var all = app.Window.FindAll(Windows.Win32.UI.Accessibility.TreeScope.TreeScope_Descendants, app.Uia.Automation.CreateTrueCondition());
        var fields = new List<string>();
        for (int index = 0; index < all.Length; index++)
        {
            Element item = Element.Of(all.GetElement(index));
            if (item.ControlType == Windows.Win32.UI.Accessibility.UIA_CONTROLTYPE_ID.UIA_EditControlTypeId || item.HasKeyboardFocus)
            {
                var box = item.Native.CurrentBoundingRectangle;
                fields.Add(string.Create(CultureInfo.InvariantCulture, $"{item.AutomationId} {item.ControlType} offscreen={item.Offscreen} focus={item.HasKeyboardFocus} {box.Width}x{box.Height}"));
            }
        }

        return "Image composer input was missing. Fields and focus in scripted chat: " + string.Join(", ", fields);
    }

    private static async Task CheckOptionsAsync(DesktopApp app)
    {
        Element provider = await app.ElementAsync("image.service", Ct);
        Element port = await app.ElementAsync("image.port", Ct);
        Element size = await app.ElementAsync("image.size", Ct);
        Element options = await app.ElementAsync("image.options", Ct);
        Element send = await app.ElementAsync("image.send", Ct);
        var left = provider.Native.CurrentBoundingRectangle;
        var middle = port.Native.CurrentBoundingRectangle;
        var right = size.Native.CurrentBoundingRectangle;
        Assert.True(left.Width > 0 && middle.Width > 0 && right.Width > 0);
        if (middle.top >= left.bottom)
        {
            Assert.True(right.top > middle.bottom && Math.Abs(right.left - left.left) <= 1);
        }
        else
        {
            Assert.True(middle.left > left.right && right.left > middle.right);
            Assert.InRange(Math.Abs(left.top - middle.top) + Math.Abs(middle.top - right.top), 0, 2);
            Assert.InRange(Math.Abs(left.bottom - middle.bottom) + Math.Abs(middle.bottom - right.bottom), 0, 2);
        }

        Assert.True(send.Native.CurrentBoundingRectangle.left - options.Native.CurrentBoundingRectangle.right >= 4);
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
