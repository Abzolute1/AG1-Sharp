using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Host;
using Ag1.Host.Egress;
using Ag1.Host.Images;
using Ag1.Testing;
using Ag1.Testing.Providers;

namespace Ag1.Desktop.UiTests.Conversation;

/// <summary>A visible owner connection, a real Host and a synthetic local WebUI reply.</summary>
[Collection(SerialTiming.Name)]
public sealed class ImageOwnerUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ordinary_send_can_generate_then_correct_an_image_without_opening_an_editor(bool dedicated)
    {
        await using var server = new FixtureServer();
        byte[] sample = await ImageCodec.EncodeAsync(Enumerable.Repeat((byte)190, 512 * 512 * 4).ToArray(), 512, 512, "image/png");
        var creating = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var editing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Respond(call => Answer(call, sample, call.Target is "/sdapi/v1/img2img" ? editing : creating));
        ProviderProfile local = ProviderProfile.LocalDefault with { Id = "image-chat", BaseUrl = new Uri(server.Origin) };
        await using DesktopHost host = await DesktopHost.StartAsync(new ProviderComposition(local, new SystemResolver(), new ProviderConnector(), new EmptyVault(), [server.Origin]), Ct);
        string session = await host.CreateSessionAsync(transcript: null);
        if (!dedicated)
        {
            var owner = await host.OwnerClientAsync();
            var listed = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(SessionId.Parse(session)));
            Assert.Equal(local.Id, listed.InUse);
            Assert.Contains(listed.Profiles, p => string.Equals(p.Id, local.Id, StringComparison.Ordinal) && string.Equals(p.Origin, server.Origin, StringComparison.Ordinal));
        }

        string preferences = DisplayPreferences.FileIn(host.Options.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(preferences)!);
        await File.WriteAllTextAsync(preferences, string.Create(CultureInfo.InvariantCulture, $"theme=Graphite\nimages.localChat=True\nimages.port={server.Port}\nwindow=20,20,1280,800,False\n"), Ct);

        // The production verifier rightly rejects hidden windows for owner-only operations.
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: false, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.ElementAsync("composer.input", Ct);
        if (dedicated)
        {
            await ImageEditorUiTests.LocalAsync(app, "composer.model");
        }

        ImageEditorUiTests.AssertOrdinary(app);
        await SendAsync(app, dedicated ? "A landscape at sunset" : "Create an image of a cow with cloud wings", creating, "Creating image");
        const string Picture = ".image1.picture";
        IReadOnlyList<Element> first = await WaitForImageAsync(app, server);
        string initial = first.First(static e => e.AutomationId.EndsWith(Picture, StringComparison.Ordinal)).AutomationId;
        await app.ElementAsync("composer.send", Ct);
        Assert.Equal(string.Empty, (await app.ElementAsync("composer.input", Ct)).ValueText);
        ImageEditorUiTests.AssertOrdinary(app);
        Keep(app, dedicated ? "dedicated" : "chat");
        await SendAsync(app, "No, make their arm robotic", editing, "Editing image");
        await app.UntilAsync(shown => shown.Any(e => e.AutomationId.EndsWith(Picture, StringComparison.Ordinal)
            && !string.Equals(initial, e.AutomationId, StringComparison.Ordinal)), "the edited picture in chat", Ct);
        await app.ElementAsync("composer.send", Ct);
        ImageEditorUiTests.AssertOrdinary(app);
        Keep(app, dedicated ? "dedicated-correction" : "chat-correction");
        if (dedicated)
        {
            const string Edit = ".image1.edit";
            IReadOnlyList<Element> results = await app.UntilAsync(static shown => shown.Any(static e => e.AutomationId.EndsWith(Edit, StringComparison.Ordinal) && e.Enabled), "inline edit action", Ct);
            Assert.Contains(results, static e => e.AutomationId.EndsWith(".image1.save", StringComparison.Ordinal) && e.Enabled);
            results.Last(static e => e.AutomationId.EndsWith(Edit, StringComparison.Ordinal) && e.Enabled).Invoke();
            (await app.ElementAsync("image.expand", Ct)).Invoke();
            await app.ElementAsync("image.radius", Ct);
            Keep(app, "optional-selection");
        }
        else
        {
            await SendAsync(app, "Write a prompt to generate an image of a cow");
            await app.UntilAsync(static shown => shown.Any(static e => e.Name.Contains("Here is a text prompt.", StringComparison.Ordinal)), "a text response", Ct);
        }

        var requests = server.Requests.Where(static r => r.Target.StartsWith("/sdapi/v1/", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["/sdapi/v1/txt2img", "/sdapi/v1/img2img"], requests.Select(static r => r.Target), StringComparer.Ordinal);
        using JsonDocument edit = JsonDocument.Parse(requests[1].Body);
        Assert.False(edit.RootElement.TryGetProperty("mask", out _));
        Assert.Equal(1, edit.RootElement.GetProperty("init_images").GetArrayLength());
        Assert.StartsWith("No, make their arm robotic", edit.RootElement.GetProperty("prompt").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stop_returns_the_draft_and_message_field_after_the_first_image_opens_a_chat()
    {
        await using var server = new FixtureServer();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Respond(call =>
        {
            if (call.Target is "/sdapi/v1/txt2img")
            {
                received.TrySetResult();
            }

            return Answer(call, [1, 2, 3], release);
        });

        await using DesktopHost host = await DesktopHost.StartAsync(new ProviderComposition(null, new SystemResolver(), new ProviderConnector(), new EmptyVault(), [server.Origin]), Ct);
        string preferences = DisplayPreferences.FileIn(host.Options.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(preferences)!);
        await File.WriteAllTextAsync(preferences, string.Create(CultureInfo.InvariantCulture, $"images.port={server.Port}\nwindow=20,20,1280,800,False\n"), Ct);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_DESKTOP_PANELS"] = "fresh" };
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: false, environment, Ct);
        const string Prompt = "A cow with cloud wings";
        (await app.ElementAsync("start.box", Ct)).SetValue(Prompt);
        (await app.ElementAsync("firstrun.images", Ct)).Invoke();
        await ImageEditorUiTests.ChosenAsync(app, "start.model");
        try
        {
            (await app.ElementAsync("start.send", Ct)).Invoke();
            await received.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            Assert.Equal("Creating image", (await app.ElementAsync("conversation.live.now", Ct)).Name);
            Assert.Equal("Working", (await app.ElementAsync("session.state", Ct)).Name);
            (await app.ElementAsync("composer.stop", Ct)).Invoke();
            await app.UntilAsync(static shown => shown.Any(static e => e.AutomationId is "composer.send")
                && shown.All(static e => e.AutomationId is not ("conversation.live.now" or "conversation.prompt.pending")), "draft restored", Ct);
            Assert.Equal(Prompt, (await app.ElementAsync("composer.input", Ct)).ValueText);
            Assert.StartsWith("Stopped", (await app.ElementAsync("image.status", Ct)).Name, StringComparison.Ordinal);
            (await app.ElementAsync("composer.input", Ct)).SetValue("New description");
            await app.UntilAsync(static shown => shown.All(static e => e.AutomationId is not "image.status"), "notice cleared on edit", Ct);
            Assert.DoesNotContain(server.Requests, static call => call.Target is "/v1/chat/completions");
            Assert.Single(server.Requests, static call => call.Target is "/sdapi/v1/txt2img");
        }
        finally
        {
            release.TrySetResult();
        }
    }

    private static async Task SendAsync(DesktopApp app, string message, TaskCompletionSource? finish = null, string? activity = null)
    {
        (await app.ElementAsync("composer.input", Ct)).SetValue(message);
        (await app.ElementAsync("composer.send", Ct)).Invoke();
        if (finish is null)
        {
            return;
        }

        try
        {
            var visible = await app.UntilAsync(shown => shown.Any(e => e.AutomationId is "conversation.live.now"
                && string.Equals(e.Name, activity, StringComparison.Ordinal)), "current image activity", Ct);
            Assert.Single(visible, static e => e.AutomationId is "conversation.live.now");
            await app.ElementAsync("composer.input", Ct);
            await app.ElementAsync("composer.stop", Ct);
            Assert.Null(Element.Find(app.Uia, app.Window, "image.status"));
            ImageEditorUiTests.AssertOrdinary(app);
        }
        finally
        {
            finish.TrySetResult();
        }
    }

    private static async Task<IReadOnlyList<Element>> WaitForImageAsync(DesktopApp app, FixtureServer server)
    {
        try
        {
            return await app.UntilAsync(static shown => shown.Any(static e => e.AutomationId.EndsWith(".image1.picture", StringComparison.Ordinal)), "the generated image in the transcript", Ct);
        }
        catch (TimeoutException failed)
        {
            Keep(app, "before-result");
            string routes = string.Join(", ", server.Requests.Select(static r => r.Target));
            throw new TimeoutException("The test chat did not return an image. Loopback routes used: " + routes, failed);
        }
    }

    private static void Keep(DesktopApp app, string state)
    {
        string folder = Path.Combine(RepositoryPaths.Root, "artifacts", "chat-image");
        Directory.CreateDirectory(folder);
        WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(240)).Save(Path.Combine(folder, state + ".png"));
    }

    private static FixtureAnswer Answer(FixtureRequest call, byte[] png, TaskCompletionSource? finish)
    {
        if (call.Target is "/sdapi/v1/img2img" or "/sdapi/v1/txt2img")
        {
            var answer = FixtureAnswer.Text(200, "{\"images\":[\"" + Convert.ToBase64String(png) + "\"]}");
            return finish is null ? answer : answer with { BeforeChunk = (_, stop) => finish.Task.WaitAsync(stop) };
        }

        if (call.Target is "/v1/models")
        {
            return FixtureAnswer.Text(200, """{"data":[{"id":"local"}]}""");
        }

        if (call.Target is not "/v1/chat/completions")
        {
            return FixtureAnswer.Text(404, "not available");
        }

        using JsonDocument body = JsonDocument.Parse(call.Body);
        bool generate = body.RootElement.TryGetProperty("tool_choice", out var choice) && choice.GetString() is "required";
        ModelEvent[] response = generate
            ? [new ToolCallStart("single", "generate_image"), new ToolCallArgsDelta("single", "{\"prompt\":\"Follow the visual request\"}"),
                new ToolCallEnd("single"), new Usage(100, 20), new Stop(StopReason.ToolUse)]
            : [new TextDelta("Here is a text prompt."), new Usage(80, 8), new Stop(StopReason.EndTurn)];
        return FixtureAnswer.EventStream(SseScript.OpenAi(response, "local"));
    }
}
