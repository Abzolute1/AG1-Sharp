using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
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

    [Fact]
    public async Task A_photo_then_a_spoken_correction_then_a_new_scene_have_distinct_sources_and_no_mask_or_replay()
    {
        await using var server = new FixtureServer();
        byte[] original = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 256, 256);
        byte[] output = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        server.Respond(call => Answer(call, output));
        var profile = ProviderProfile.LocalDefault with { BaseUrl = new Uri(server.Origin) };
        var providers = new ProviderComposition(profile, new ScriptedResolver(), new ProviderConnector(), new EmptyVault(), [server.Origin]);
        await using HostBench bench = await HostBench.StartAsync(providers: providers);
        TestClient owner = await bench.ConnectAsync();
        SessionInfoBody session = await owner.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody());
        string path = Path.Combine(bench.NewDirectory(), "desktop-portrait.png");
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
        Assert.Equal((256, 256), (last.Width, last.Height));
        await bench.RestartAsync();
        owner = await bench.ConnectAsync();
        ConversationBody second = await SendAsync(Arm, permission with { Source = last });
        Assert.Equal(2, second.Turns.Count);
        Assert.Equal(Arm, second.Turns[^1].Prompt);
        var edited = Assert.IsType<ImagePart>(ChatImageSource.From(second.Turns[^1].Answers[^1].Images));
        Assert.Equal((256, 256), (edited.Width, edited.Height));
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

        Assert.Equal(4, server.Requests.Count(static call => call.Target is "/v1/chat/completions"));
        Assert.All(server.Requests, static call => Assert.Null(call.Header("Authorization")));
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
