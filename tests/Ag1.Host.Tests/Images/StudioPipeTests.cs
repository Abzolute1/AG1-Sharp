using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Images;

/// <summary>The shipped router and egress path over a real pipe. Only synthetic pixels and loopback servers.</summary>
public sealed class StudioPipeTests : IAsyncDisposable
{
    private readonly FixtureServer _server = new();

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task Only_the_owner_can_open_or_render_an_image_and_opening_works_offline()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 65, 48);
        var file = new ImagePrepareBody(png);
        var request = new ImageRenderBody(ImageStudio.Local, "Make the sky blue", 512, 512, Port: _server.Port);
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await using TestClient script = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);
        ImageCanvasBody preview = await owner.CallAsync<ImagePrepareBody, ImageCanvasBody>(ImageMethods.Prepare, file);
        Assert.Equal((65, 48), (preview.Width, preview.Height));
        HostCallException decode = await Assert.ThrowsAsync<HostCallException>(() =>
            script.CallAsync<ImagePrepareBody, ImageCanvasBody>(ImageMethods.Prepare, file));
        HostCallException render = await Assert.ThrowsAsync<HostCallException>(() => SendAsync(script, request));
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, decode.Code);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, render.Code);
        HostCallException blocked = await Assert.ThrowsAsync<HostCallException>(() => SendAsync(owner, request));
        Assert.Equal(ErrorCodes.OfflineViolation.Value, blocked.Code);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_local_generation_and_edit_use_only_the_selected_loopback_server_and_no_key()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        _server.Respond(call => call.Target is "/sdcpp/v1/capabilities" ? FixtureAnswer.Text(404, "WebUI") : FixtureAnswer.Text(200, "{\"images\":[\"" + Convert.ToBase64String(png) + "\"]}"));
        var vault = new InMemoryVault(Redactor.Shared);
        var resolver = new ScriptedResolver();
        var providers = new ProviderComposition(ProviderProfile.LocalDefault, resolver, new ProviderConnector(), vault, [_server.Origin]);
        await using HostBench bench = await HostBench.StartAsync(providers: providers);
        TestClient owner = await bench.ConnectAsync();
        var request = new ImageRenderBody(ImageStudio.Local, "A turquoise lake", 512, 512, Port: _server.Port);

        ImageCanvasBody first = await SendAsync(owner, request);
        ImageCanvasBody next = await SendAsync(owner, request with { Source = first.Png, Prompt = "Add a canoe" });

        Assert.Equal((512, 512), (next.Width, next.Height));
        Assert.Equal(["/sdapi/v1/txt2img", "/sdcpp/v1/capabilities", "/sdapi/v1/img2img"], _server.Requests.Select(static call => call.Target), StringComparer.Ordinal);
        Assert.All(_server.Requests, static call =>
        {
            Assert.Equal(call.Target is "/sdcpp/v1/capabilities" ? "GET" : "POST", call.Method);
            Assert.Null(call.Header("Authorization"));
        });
        Assert.Empty(resolver.Asked);
        Assert.Equal(0, vault.Asked);
    }

    [Fact]
    public async Task A_chat_without_a_language_model_keeps_images_and_edits_across_restart()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        _server.Respond(call => call.Target is "/sdcpp/v1/capabilities" ? FixtureAnswer.Text(404, "WebUI") : FixtureAnswer.Text(200, "{\"images\":[\"" + Convert.ToBase64String(png) + "\"]}"));
        await using HostBench bench = await LocalAsync();
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await NewChatAsync(owner);
        var request = new ImageRenderBody(ImageStudio.Local, "The harbour at dawn", 512, 512, Port: _server.Port) { SessionId = session.SessionId };

        ImageCanvasBody first = await SendAsync(owner, request);
        Assert.NotNull(first.SavedTurn);
        ImageCanvasBody second = await SendAsync(owner, request with { Prompt = "Add one gull", Source = first.Png });
        Assert.NotNull(second.SavedTurn);
        Assert.NotEqual(first.SavedTurn, second.SavedTurn);
        await bench.RestartAsync();
        TestClient back = await bench.ConnectAsync();
        SessionInfoBody listed = Assert.Single((await back.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody())).Sessions);
        Assert.Equal(request.Prompt, listed.Title);
        Assert.NotEqual(true, listed.Busy);
        ConversationBody page = await ReadAsync(back, session);
        Assert.Equal([request.Prompt, "Add one gull"], page.Turns.Select(static t => t.Prompt), StringComparer.Ordinal);
        Assert.Equal(first.SavedTurn, page.Turns[0].TurnId);
        Assert.Equal(second.SavedTurn, page.Turns[1].TurnId);
        Assert.All(page.Turns, static t =>
        {
            Assert.Equal(TurnOutcome.EndTurn, t.Outcome);
            Assert.Equal(t.Seq, t.EndedSeq);
            ConversationAnswerBody answer = Assert.Single(t.Answers);
            Assert.Equal(0, answer.InputTokens + answer.OutputTokens);
            Assert.Empty(answer.Text);
            Assert.Single(answer.Images!);
        });
        ConversationImageBody image = Assert.Single(Assert.Single(page.Turns[1].Answers).Images!);
        Assert.Equal("image/png", image.MediaType);
        Assert.Equal((512, 512), (image.Width, image.Height));
        var read = new ImageReadBody(session.SessionId, image.Digest!.Value, 256, WithFile: true);
        ImageReadResultBody bytes = await back.CallAsync<ImageReadBody, ImageReadResultBody>(ImageMethods.Read, read);
        Assert.Equal(second.Png.ToArray(), Convert.FromBase64String(bytes.File!));
        var events = await bench.EventsAsync();
        Assert.Equal([false, true], events.OfType<SessionImageCreated>().Select(static i => i.Edited));
        Assert.Empty(events.OfType<TurnModelRequested>());
        Assert.Empty(events.OfType<ContextRecorded>());
        Assert.Equal(2, _server.Requests.Count(static call => call.Method is "POST"));
        Assert.Single(_server.Requests, static call => call.Method is "GET" && call.Target is "/sdcpp/v1/capabilities");
    }

    [Fact]
    public async Task A_reopened_image_model_can_edit_the_last_picture_but_never_one_from_another_chat()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        _server.Respond(call => call.Target is "/sdcpp/v1/capabilities" ? FixtureAnswer.Text(404, "WebUI") : FixtureAnswer.Text(200, "{\"images\":[\"" + Convert.ToBase64String(png) + "\"]}"));
        await using HostBench bench = await LocalAsync();
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await NewChatAsync(owner);
        var request = new ImageRenderBody(ImageStudio.Local, "A person by the shore", 512, 512, Port: _server.Port) { SessionId = session.SessionId };
        ImageCanvasBody first = await SendAsync(owner, request);
        await bench.RestartAsync();
        TestClient back = await bench.ConnectAsync();
        ConversationBody page = await ReadAsync(back, session);
        ConversationImageBody picture = Assert.Single(Assert.Single(Assert.Single(page.Turns).Answers).Images!);
        Assert.NotNull(picture.Digest);
        var edit = request with { Prompt = "No, make their arm robotic", Previous = picture.Digest };
        var other = await NewChatAsync(back);
        foreach (var invalid in new[] { edit with { SessionId = other.SessionId }, edit with { SessionId = null },
            edit with { Source = first.Png }, edit with { Prompt = "Create an image of a cow" } })
        {
            HostCallException error = await Assert.ThrowsAsync<HostCallException>(() => SendAsync(back, invalid));
            Assert.Equal(ErrorCodes.ProviderRequestInvalid.Value, error.Code);
        }

        Assert.Single(_server.Requests);
        var second = await SendAsync(back, edit);
        Assert.NotNull(second.SavedTurn);
        Assert.Equal(["/sdapi/v1/txt2img", "/sdapi/v1/img2img"], _server.Requests.Where(static call => call.Method is "POST").Select(static r => r.Target), StringComparer.Ordinal);
        Assert.Equal([false, true], (await bench.EventsAsync()).OfType<SessionImageCreated>().Select(static i => i.Edited));
    }

    [Fact]
    public async Task An_image_can_be_stopped_and_a_second_send_cannot_queue_or_leave_a_phantom_entry()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.Answer(FixtureAnswer.Text(200, "{}") with
        {
            BeforeChunk = (_, stop) =>
            {
                started.TrySetResult();
                return release.Task.WaitAsync(stop);
            },
        });
        await using HostBench bench = await LocalAsync();
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await NewChatAsync(owner);
        var request = new ImageRenderBody(ImageStudio.Local, "Overcast sky", 512, 512, Port: _server.Port) { SessionId = session.SessionId };
        Task<ImageCanvasBody> draw = SendAsync(owner, request);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            HostCallException busy = await Assert.ThrowsAsync<HostCallException>(() => SendAsync(owner, request));
            Assert.Equal(ErrorCodes.SessionNotActive.Value, busy.Code);
            TurnStopResultBody stopped = await owner.CallAsync<SessionRefBody, TurnStopResultBody>(UiMethods.TurnStop, new SessionRefBody(session.SessionId));
            Assert.True(stopped.Stopped);
            HostCallException cancelled = await Assert.ThrowsAsync<HostCallException>(() => draw);
            Assert.Equal(ErrorCodes.ToolCancelled.Value, cancelled.Code);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Single(_server.Requests);
        Assert.Empty((await ReadAsync(owner, session)).Turns);
        Assert.Empty((await bench.EventsAsync()).OfType<SessionImageCreated>());
        Assert.NotEqual(true, Assert.Single((await owner.CallAsync<EmptyBody, SessionListBody>(UiMethods.SessionList, new EmptyBody())).Sessions).Busy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Closed_and_deleted_chats_make_no_provider_request(bool deleted)
    {
        await using HostBench bench = await LocalAsync();
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await NewChatAsync(owner);
        var reference = new SessionRefBody(session.SessionId);
        if (deleted)
        {
            await owner.CallAsync<SessionRefBody, SessionDeleteResultBody>(SessionMethods.Delete, reference);
        }
        else
        {
            await owner.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, reference);
        }

        var request = new ImageRenderBody(ImageStudio.Local, "A waterfall", 512, 512, Port: _server.Port) { SessionId = session.SessionId };
        HostCallException error = await Assert.ThrowsAsync<HostCallException>(() => SendAsync(owner, request));
        Assert.Equal(deleted ? ErrorCodes.EntityNotFound.Value : ErrorCodes.SessionNotActive.Value, error.Code);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_twenty_megabyte_photo_is_prepared_once_and_only_on_its_original_owner_pipe()
    {
        byte[] photo = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        Array.Resize(ref photo, ImageStudio.MaxImportBytes);
        "strip-this-marker"u8.CopyTo(photo.AsSpan(photo.Length - 32));
        var first = new ImagePrepareBody(photo.AsMemory(0, ImageStudio.MaxPartBytes)) { Transfer = 7 };
        var last = new ImagePrepareBody(photo.AsMemory(ImageStudio.MaxPartBytes)) { Transfer = 7 };
        await using HostBench bench = await HostBench.StartAsync();
        TestClient window = await bench.ConnectAsync();
        TestClient another = await bench.ConnectAsync();
        await using TestClient script = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);

        HostCallException blocked = await Assert.ThrowsAsync<HostCallException>(() =>
            script.CallAsync<ImagePrepareBody, EmptyBody>(ImageMethods.Stage, first));
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, blocked.Code);
        await window.CallAsync<ImagePrepareBody, EmptyBody>(ImageMethods.Stage, first);
        HostCallException other = await Assert.ThrowsAsync<HostCallException>(() =>
            another.CallAsync<ImagePrepareBody, ImageCanvasBody>(ImageMethods.Prepare, last));
        Assert.Equal(ErrorCodes.PreconditionViolated.Value, other.Code);
        ImageCanvasBody result = await window.CallAsync<ImagePrepareBody, ImageCanvasBody>(ImageMethods.Prepare, last);
        Assert.Equal((512, 512), (result.Width, result.Height));
        Assert.Equal(-1, result.Png.Span.IndexOf("strip-this-marker"u8));
        await Assert.ThrowsAsync<HostCallException>(() =>
            window.CallAsync<ImagePrepareBody, ImageCanvasBody>(ImageMethods.Prepare, last));
        Assert.Empty(_server.Requests);
    }

    private Task<HostBench> LocalAsync() => HostBench.StartAsync(providers: new ProviderComposition(
        ProviderProfile.LocalDefault, new ScriptedResolver(), new ProviderConnector(), new InMemoryVault(Redactor.Shared), [_server.Origin]));

    private static Task<SessionInfoBody> NewChatAsync(TestClient owner) =>
        owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody());

    private static Task<ConversationBody> ReadAsync(TestClient owner, SessionInfoBody session) =>
        owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 10));

    [Fact]
    public async Task Cloud_edits_require_fresh_consent_and_the_host_injects_only_the_OpenAI_key()
    {
        const string sample = "image-test-value-1f34f069";
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 1024, 1024);
        _server.Respond(_ => FixtureAnswer.Text(200, "{\"data\":[{\"b64_json\":\"" + Convert.ToBase64String(png) + "\"}]}"));
        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("openai", sample);
        var resolver = new ScriptedResolver().Answer("api.openai.com", "93.184.215.14");
        var providers = new ProviderComposition(ProviderProfile.LocalDefault, resolver, new FixtureConnector(_server), vault, []);
        await using HostBench bench = await HostBench.StartAsync(offline: false, providers: providers);
        TestClient owner = await bench.ConnectAsync();
        var request = new ImageRenderBody(ImageStudio.OpenAi, "Add a scarf", 1024, 1024, Model: "gpt-image-2", Source: png);

        await Assert.ThrowsAsync<HostCallException>(() => SendAsync(owner, request));
        Assert.Empty(resolver.Asked);
        Assert.Equal(0, vault.Asked);
        ImageCanvasBody image = await SendAsync(owner, request with { SendToOpenAi = true });
        await Assert.ThrowsAsync<HostCallException>(() => SendAsync(owner, request));
        Assert.Equal((1024, 1024), (image.Width, image.Height));
        FixtureRequest call = Assert.Single(_server.Requests);
        Assert.Equal("/v1/images/edits", call.Target);
        Assert.Equal("Bearer " + sample, call.Header("Authorization"));
        Assert.DoesNotContain(sample, Encoding.UTF8.GetString(call.Body.Span), StringComparison.Ordinal);
        Assert.Equal(1, vault.Asked);
    }

    private static Task<ImageCanvasBody> SendAsync(TestClient owner, ImageRenderBody request) =>
        owner.CallAsync<ImageRenderBody, ImageCanvasBody>(ImageMethods.Render, request);
}
