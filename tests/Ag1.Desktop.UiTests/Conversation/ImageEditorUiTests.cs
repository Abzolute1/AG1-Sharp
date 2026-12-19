using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Images;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Conversation;

/// <summary>The real editor under UI Automation, with no keyboard or pointer input and no external provider.</summary>
[Collection(SerialTiming.Name)]
public sealed class ImageEditorUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_window_can_open_Images_before_a_chat_or_model_is_ready()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("state.images", Ct)).Invoke();
        Element box = await app.ElementAsync("start.box", Ct);
        await app.ElementAsync("image.send", Ct);
        Assert.Null(Element.Find(app.Uia, app.Window, "image.prompt"));
        Assert.Null(Element.Find(app.Uia, app.Window, "image.attach"));
        Assert.Null(Element.Find(app.Uia, app.Window, "image.consent"));
        Assert.False((await ButtonAsync(app, "Generate image", enabled: false)).Enabled);
        box.SetValue("A landscape");
        (await app.ElementAsync("image.options", Ct)).Invoke();
        Assert.Equal("7860", (await app.ElementAsync("image.port", Ct)).ValueText);
        Assert.Equal("A landscape", box.ValueText);
        (await app.ElementAsync("image.options", Ct)).Invoke();
        Assert.True((await ButtonAsync(app, "Generate image", enabled: true)).Enabled);
        (await app.ElementAsync("image.close", Ct)).Invoke();
        await app.UntilAsync(static shown => shown.All(static e => e.AutomationId is not ("image.tools" or "image.send" or "image.options")), "message mode restored", Ct);
    }

    [Fact]
    public async Task Choosing_an_earlier_version_and_starting_fresh_change_the_next_request()
    {
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        byte[] pixels = Enumerable.Repeat((byte)255, 128 * 128 * 4).ToArray();
        byte[] sample = await ImageCodec.EncodeAsync(pixels, 128, 128, "image/png");
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, static _ => new ConversationBody([], More: false));
            scripted.Answer<ImageRenderBody, ImageCanvasBody>(ImageMethods.Render, _ => new ImageCanvasBody(128, 128, sample, 128, 128, pixels, false));
        });
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + TypedId.Format(scene.Tidy), Ct)).Select();
        (await app.ElementAsync("composer.images", Ct)).Invoke();
        (await app.ElementAsync("composer.input", Ct)).SetValue("Make a square");
        (await ButtonAsync(app, "Generate image", enabled: true)).Invoke();
        (await app.ElementAsync("image.expand", Ct)).Invoke();
        await app.ElementAsync("image.radius", Ct);
        (await app.ElementAsync("image.expand", Ct)).Invoke();

        (await app.ElementAsync("composer.input", Ct)).SetValue("Brighten");
        (await ButtonAsync(app, "Edit whole image", enabled: true)).Invoke();
        await app.UntilAsync(static shown => shown.Any(static e => string.Equals(e.Name, "2 / 2", StringComparison.Ordinal)), "edited canvas", Ct);
        (await app.ElementAsync("image.previous", Ct)).Invoke();
        await app.UntilAsync(static shown => shown.Any(static e => string.Equals(e.Name, "1 / 2", StringComparison.Ordinal)), "older result", Ct);
        (await app.ElementAsync("image.new", Ct)).Invoke();
        (await app.ElementAsync("composer.input", Ct)).SetValue("A new scene");
        (await ButtonAsync(app, "Generate image", enabled: true)).Invoke();
        await app.UntilAsync(static shown => shown.Any(static e => string.Equals(e.Name, "3 / 3", StringComparison.Ordinal)), "new result", Ct);
        ImageRenderBody[] calls = [.. host.Calls.Where(static call => string.Equals(call.Method, ImageMethods.Render, StringComparison.Ordinal))
            .Select(static call => IpcBody.Decode<ImageRenderBody>(call.Body))];
        Assert.Equal(3, calls.Length);
        Assert.Null(calls[0].Source);
        Assert.Equal(sample, calls[1].Source!.Value.ToArray());
        Assert.Null(calls[2].Source);
        Assert.All(calls, static call => Assert.Null(call.Mask));
        Assert.All(calls, call => Assert.Equal(scene.Tidy, call.SessionId));
        Assert.False(host.WasCalled(UiMethods.PromptSend));
    }

    internal static async Task<Element> ButtonAsync(DesktopApp app, string name, bool enabled)
    {
        bool Match(Element item) => item.ControlType == UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId && item.Enabled == enabled && string.Equals(item.Name, name, StringComparison.Ordinal);
        IReadOnlyList<Element> shown = await app.UntilAsync(items => items.Any(Match), name, Ct);
        return shown.First(Match);
    }
}
