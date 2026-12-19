using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Providers;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Images;

/// <summary>The real owner pipe, model, renderer and persisted conversation with both remote peers replaced by one offline fixture.</summary>
public sealed class ConversationImageToolTests
{
    private const string Outfit = "Make me have a flanell outfit, preserve my face and all other features";
    private const string Arm = "No, make their arm robotic";
    private const string Cow = "Create an image of a cow with cloud wings";
    private const string Discuss = "Write a prompt to generate an image of a cow";

    [Theory]
    [InlineData(false, 256, 256, 256, 256)]
    [InlineData(true, 312, 488, 312, 488)]
    [InlineData(true, 392, 1568, 384, 1536)]
    public async Task A_photo_then_a_spoken_correction_then_a_new_scene_have_distinct_sources_and_no_mask_or_replay(bool jpeg, int width, int height, int expectedWidth, int expectedHeight)
    {
        await using var server = new FixtureServer();
        byte[] original = await ImageSamples.EncodeAsync(jpeg ? BitmapEncoder.JpegEncoderId : BitmapEncoder.PngEncoderId, width, height);
        byte[] output = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        server.Respond(call => Answer(call, output));
        var profile = ProviderProfile.LocalDefault with { BaseUrl = new Uri(server.Origin) };
        var providers = new ProviderComposition(profile, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [server.Origin]);
        await using HostBench bench = await HostBench.StartAsync(providers: providers);
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody());
        ModelListBody list = await owner.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(session.SessionId));
        Assert.Equal(profile.Id, list.InUse);
        Assert.Contains(list.Profiles, p => string.Equals(p.Id, list.InUse, StringComparison.Ordinal) && string.Equals(p.Origin, server.Origin, StringComparison.Ordinal));
        string path = Path.Combine(bench.NewDirectory(), jpeg ? "desktop-portrait.jpg" : "desktop-portrait.png");
        await File.WriteAllBytesAsync(path, original, TestContext.Current.CancellationToken);
        var permission = new ImageTool(512, 512, server.Port);

        async Task<ConversationBody> SendAsync(string words, ImageTool allowed, string? picture = null)
        {
            var send = new PromptSendBody(session.SessionId, words, picture is null ? null : [picture]) { Images = allowed };
            TurnResultBody result = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, send);
            Assert.True(result.Outcome == TurnOutcome.EndTurn, $"{result.Outcome}: {result.ErrorCode} {result.ErrorMessage}");
            return await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 10));
        }

        ConversationBody first = await SendAsync(Outfit, permission, path);
        var last = Assert.IsType<ImagePart>(ChatImageSource.From(first.Turns[^1].Answers[^1].Images));
        Assert.Equal((expectedWidth, expectedHeight), (last.Width, last.Height));
        await bench.RestartAsync();
        owner = await bench.ConnectAsync();
        ConversationBody second = await SendAsync(Arm, permission with { Source = last });
        Assert.Equal(2, second.Turns.Count);
        Assert.Equal(Arm, second.Turns[^1].Prompt);
        var edited = Assert.IsType<ImagePart>(ChatImageSource.From(second.Turns[^1].Answers[^1].Images));
        Assert.Equal((expectedWidth, expectedHeight), (edited.Width, edited.Height));
        ConversationBody third = await SendAsync(Cow, permission with { Source = edited });
        var made = Assert.IsType<ImagePart>(ChatImageSource.From(third.Turns[^1].Answers[^1].Images));
        Assert.Equal((512, 512), (made.Width, made.Height));
        ConversationBody final = await SendAsync(Discuss, permission with { Source = made });
        Assert.Equal(4, final.Turns.Count);
        Assert.Equal("Here is a text prompt.", final.Turns[^1].Answers[^1].Text);
        Assert.Empty(final.Turns[^1].Answers[^1].Images ?? []);
        Assert.Equal(original, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        var renders = server.Requests.Where(static call => call.Target.StartsWith("/sdapi/v1/", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["/sdapi/v1/img2img", "/sdapi/v1/img2img", "/sdapi/v1/txt2img"], renders.Select(static r => r.Target), StringComparer.Ordinal);
        for (int i = 0; i < renders.Length; i++)
        {
            using JsonDocument body = JsonDocument.Parse(renders[i].Body);
            Assert.False(body.RootElement.TryGetProperty("mask", out _));
            Assert.Equal(i < 2, body.RootElement.TryGetProperty("init_images", out _));
            Assert.DoesNotContain("desktop-portrait", body.RootElement.GetRawText(), StringComparison.Ordinal);
            if (i < 2)
            {
                Assert.StartsWith(i == 0 ? Outfit : Arm, body.RootElement.GetProperty("prompt").GetString(), StringComparison.Ordinal);
            }
        }

        FixtureRequest[] chats = [.. server.Requests.Where(static call => call.Target is "/v1/chat/completions")];
        Assert.Equal(4, chats.Length);
        Assert.Equal(last.Digest, Ag1.Domain.Primitives.Sha256Digest.Compute(Assert.Single(Photos(chats[1]))));
        Assert.NotEqual(last.Digest, Ag1.Domain.Primitives.Sha256Digest.Compute(Assert.Single(Photos(chats[0]))));
        Assert.Empty(Photos(chats[2]));
        Assert.All(server.Requests, static call => Assert.Null(call.Header("Authorization")));
    }

    [Fact]
    public async Task A_real_photo_survives_a_short_discussion_and_a_restart_without_another_upload()
    {
        await using var server = new FixtureServer();
        byte[] original = await ImageSamples.EncodeAsync(BitmapEncoder.JpegEncoderId, 312, 488);
        byte[] output = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        server.Respond(call => Answer(call, output));
        var profile = ProviderProfile.LocalDefault with { BaseUrl = new Uri(server.Origin) };
        var providers = new ProviderComposition(profile, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [server.Origin]);
        await using HostBench bench = await HostBench.StartAsync(providers: providers);
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody());
        string path = Path.Combine(bench.NewDirectory(), "my-photo.jpg");
        await File.WriteAllBytesAsync(path, original, TestContext.Current.CancellationToken);
        var identify = new PromptSendBody(session.SessionId, "What am I wearing?", [path]);
        var first = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, identify);
        Assert.Equal(TurnOutcome.EndTurn, first.Outcome);
        await bench.RestartAsync();
        owner = await bench.ConnectAsync();
        var read = new ConversationReadBody(session.SessionId, 10);
        ConversationTurnBody turn = Assert.Single((await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, read)).Turns);
        Assert.NotNull(turn.UploadedImage);
        var source = new ChatPictureTurn(true, turn.Prompt, turn.UploadedImage, null);
        var photo = Assert.IsType<ImagePart>(ChatPictureTurn.Recent([source]));
        Assert.Equal(turn.UploadedImage, photo.Digest);
        Assert.Equal("previous.jpg", photo.Name);
        string question = "What color is my shirt?";
        var reply = new ChatPictureTurn(true, question, null, null);
        Assert.Equal(photo, ChatPictureTurn.Recent([reply, source]));
        Assert.Null(ChatPictureTurn.Recent([source with { Upload = null }]));
        Assert.Null(ChatPictureTurn.Recent([source with { Eligible = false }]));
        Assert.Null(ChatPictureTurn.Recent([reply with { Prompt = "Explain a sorting algorithm" }, source]));
        Assert.Null(ChatPictureTurn.Recent([reply, reply, reply, reply, source]));
        var ask = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session.SessionId, question));
        Assert.Equal(TurnOutcome.EndTurn, ask.Outcome);
        var permission = new ImageTool(512, 512, server.Port) { Source = photo };
        var send = new PromptSendBody(session.SessionId, Outfit) { Images = permission };
        var finish = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, send);
        Assert.True(finish.Outcome == TurnOutcome.EndTurn, $"{finish.Outcome}: {finish.ErrorCode} {finish.ErrorMessage}");
        var render = Assert.Single(server.Requests, static call => call.Target.StartsWith("/sdapi/v1/", StringComparison.Ordinal));
        Assert.Equal("/sdapi/v1/img2img", render.Target);
        using JsonDocument body = JsonDocument.Parse(render.Body);
        Assert.StartsWith(Outfit, body.RootElement.GetProperty("prompt").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("my-photo", body.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.False(body.RootElement.TryGetProperty("mask", out _));
        Assert.Equal(original, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_tool_reports_its_real_operation_and_a_request_for_words_never_signals_a_render()
    {
        await using var server = new FixtureServer();
        byte[] output = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        server.Respond(call => Answer(call, output));
        var profile = ProviderProfile.LocalDefault with { BaseUrl = new Uri(server.Origin) };
        var providers = new ProviderComposition(profile, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [server.Origin]);
        await using HostBench bench = await HostBench.StartAsync(providers: providers);
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody());
        TestClient watcher = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        await watcher.SubscribeAsync();
        var permission = new ImageTool(512, 512, server.Port);
        var make = new PromptSendBody(session.SessionId, Cow) { Images = permission };
        var first = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, make);
        Assert.Equal(TurnOutcome.EndTurn, first.Outcome);
        var page = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 2));
        var photo = Assert.IsType<ImagePart>(ChatImageSource.From(page.Turns[^1].Answers[^1].Images));
        var edit = new PromptSendBody(session.SessionId, Arm) { Images = permission with { Source = photo } };
        var second = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, edit);
        Assert.Equal(TurnOutcome.EndTurn, second.Outcome);
        var write = new PromptSendBody(session.SessionId, Discuss) { Images = permission };
        var third = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, write);
        Assert.Equal(TurnOutcome.EndTurn, third.Outcome);
        await watcher.WaitForBroadcastAsync<TurnTextBody>(UiMethods.TurnText, static message => message.Text is "Here is a text prompt.");
        var notices = watcher.EventsOf<TurnActivityBody>(UiMethods.TurnActivity)
            .Where(static body => body.State is TurnActivityStates.CreatingImage or TurnActivityStates.EditingImage);
        Assert.Equal([new TurnActivityBody(session.SessionId, first.TurnId, TurnActivityStates.CreatingImage),
            new TurnActivityBody(session.SessionId, second.TurnId, TurnActivityStates.EditingImage)], notices);

        var events = await bench.EventsAsync();
        var imageOnly = ToolCatalogCodec.SurfaceDigest([ImageTool.LocalFunction]);
        var turns = events.OfType<TurnStarted>().ToArray();
        Assert.Equal(3, turns.Length);
        Assert.Equal(imageOnly, turns[0].ToolSurface);
        Assert.Equal(imageOnly, turns[1].ToolSurface);
        Assert.NotEqual(imageOnly, turns[2].ToolSurface);
        Assert.Equal(turns.Select(static turn => turn.ToolSurface), events.OfType<ContextCompiled>().Select(static item => item.Parts!.Tools));
        using JsonDocument normal = JsonDocument.Parse(server.Requests.Last(static call => call.Target is "/v1/chat/completions").Body);
        var names = normal.RootElement.GetProperty("tools").EnumerateArray().Select(static entry => entry.GetProperty("function").GetProperty("name").GetString()).ToArray();
        Assert.Contains("read", names, StringComparer.Ordinal);
        Assert.DoesNotContain(ImageTool.FunctionName, names, StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_small_local_window_budgets_one_image_function_even_after_reopening_the_picture()
    {
        await using var server = new FixtureServer();
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        server.Respond(call => Answer(call, png));
        var profile = ProviderProfile.LocalDefault with { BaseUrl = new Uri(server.Origin), ContextWindow = 8_192, MaxOutputTokens = 2_048 };
        var providers = new ProviderComposition(profile, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [server.Origin]);
        await using HostBench bench = await HostBench.StartAsync(providers: providers);
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody());
        var tool = new ImageTool(512, 512, server.Port);
        var first = new PromptSendBody(session.SessionId, Cow) { Images = tool };
        TurnResultBody created = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, first);
        Assert.True(created.Outcome == TurnOutcome.EndTurn, created.ErrorMessage);
        var read = new ConversationReadBody(session.SessionId, 5);
        var page = await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, read);
        var source = Assert.IsType<ImagePart>(ChatImageSource.From(page.Turns[^1].Answers[^1].Images));

        await bench.RestartAsync();
        owner = await bench.ConnectAsync();
        var edit = new PromptSendBody(session.SessionId, "No make the left arm robotic") { Images = tool with { Source = source } };
        TurnResultBody edited = await owner.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, edit);
        Assert.True(edited.Outcome == TurnOutcome.EndTurn, edited.ErrorMessage);

        var events = await bench.EventsAsync();
        var surface = ToolCatalogCodec.SurfaceDigest([ImageTool.LocalFunction]);
        Assert.Equal([surface, surface], events.OfType<TurnStarted>().Select(static started => started.ToolSurface));
        Assert.Equal([surface, surface], events.OfType<ContextCompiled>().Select(static compile => compile.Parts!.Tools));
        Assert.Equal(2, server.Requests.Count(static r => r.Target is "/v1/chat/completions"));
        Assert.Single(server.Requests, static r => r.Target is "/sdapi/v1/txt2img");
        Assert.Single(server.Requests, static r => r.Target is "/sdapi/v1/img2img");
    }

    private static byte[][] Photos(FixtureRequest chat)
    {
        using JsonDocument body = JsonDocument.Parse(chat.Body);
        return [.. body.RootElement.GetProperty("messages").EnumerateArray()
            .Where(static message => message.TryGetProperty("content", out var content) && content.ValueKind is JsonValueKind.Array)
            .SelectMany(static message => message.GetProperty("content").EnumerateArray())
            .Where(static item => item.TryGetProperty("image_url", out _))
            .Select(static item =>
            {
                string url = item.GetProperty("image_url").GetProperty("url").GetString()!;
                Assert.StartsWith("data:image/", url, StringComparison.Ordinal);
                return Convert.FromBase64String(url[(url.IndexOf(',', StringComparison.Ordinal) + 1)..]);
            })];
    }

    private static FixtureAnswer Answer(FixtureRequest call, byte[] png)
    {
        if (call.Target is "/sdapi/v1/img2img" or "/sdapi/v1/txt2img")
        {
            return FixtureAnswer.Text(200, "{\"images\":[\"" + Convert.ToBase64String(png) + "\"]}");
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
