using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host.Images;
using Ag1.Host.Metering;
using Ag1.Testing.Manifest;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Images;

/// <summary>Owner message to the real local renderer, with synthetic provider events and no network.</summary>
public sealed class ChatImageProviderTests : IDisposable
{
    private static readonly ImageTool Local = new(512, 512, 7860) { Required = true };
    private static readonly ProviderProfile OpenAi = new("openai", ProviderProtocol.OpenAiResponses, new Uri("https://api.openai.com"), "gpt-6.2-astra", 400_000, 128_000, SecretRef: "openai");
    private static readonly PromptSendBody Owner = new(SessionId.Parse("ses_0000000000000000000000000000000e"), "Create an image of a cow with cloud wings") { Images = Local };
    private static readonly ModelRequest Ask = new ModelRequest("Be helpful.", [new UserMessage(Owner.Prompt)], [], 1_200, ModelEffort.None).WithImages(Local);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _folder = TestManifest.CreateFolder("ag1s-chat-images-");

    public void Dispose() => TestManifest.DeleteFolder(_folder);

    [Fact]
    public void The_host_can_only_offer_images_for_the_original_owner_message()
    {
        var untrusted = Assert.Throws<Ag1Exception>(() => ChatImageTool.ForMessage(owner: false, Owner));
        Assert.Equal(ErrorCodes.RoleNotPermitted, untrusted.Code);
        Assert.Null(ChatImageTool.ForMessage(owner: true, Owner with { Images = null }));
        Assert.Null(ChatImageTool.ForMessage(owner: true, Owner with { Attachments = ["chosen"] }));
        Assert.Null(ChatImageTool.ForMessage(owner: true, Owner with { Prompt = "/skill make a picture" }));
        Assert.Null(ChatImageTool.ForMessage(owner: true, Owner with { Prompt = "Create a text prompt for a cow illustration" }));
        Assert.Null(ChatImageTool.ForMessage(owner: true, Owner with { Prompt = "Run checks" }));
        Assert.True(ChatImageTool.ForMessage(owner: true, Owner with { Images = Local with { Required = false } })!.Required);
        Assert.False(ChatImageTool.ForMessage(owner: true, Owner with { Prompt = "A painting might help" })!.Required);
        Assert.Throws<Ag1Exception>(() => ChatImageTool.ForMessage(owner: true, Owner with { Images = Local with { LocalPort = 80 } }));
        Assert.Throws<Ag1Exception>(() => ChatImageTool.ForMessage(owner: true, Owner with { Images = Local with { OpenAiModel = "unknown" } }));
    }

    [Fact]
    public async Task One_streamed_call_becomes_one_local_render_and_one_image_in_the_normal_answer()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        var local = new ImageServer(png);
        var model = new Model(
            new TextDelta("I'll make that."), new ToolCallStart("abc", "generate_image"),
            new ToolCallArgsDelta("abc", "{\"prompt\":\"A cow with "), new ToolCallArgsDelta("abc", "wings of clouds\"}"),
            new ToolCallEnd("abc"), new Usage(21, 7), new Stop(StopReason.ToolUse));
        List<ModelEvent> events = await CollectAsync(WithRenderer(model, local), Ask);
        Assert.Equal("generate_image", Assert.Single(model.Request!.Tools).Name);
        Assert.Null(model.Request.ImageToolForTurn());
        Assert.Equal("A cow with wings of clouds", Assert.Single(local.Prompts));
        Assert.Equal(new Usage(21, 7), Assert.Single(events.OfType<Usage>()));
        Assert.Empty(events.OfType<ToolCallStart>());
        Assert.Empty(events.OfType<TextDelta>());
        Assert.NotEmpty(Assert.Single(events.OfType<ImageOutput>()).Base64);
        Assert.Equal(new Stop(StopReason.EndTurn), events[^1]);
    }

    [Theory]
    [InlineData("{\"prompt\":\"ok\",\"url\":\"http://example.test\"}")]
    [InlineData("{\"prompt\":\"ok\",\"port\":1234}")]
    [InlineData("{\"prompt\":\"a\",\"prompt\":\"b\"}")]
    [InlineData("{\"prompt\":null}")]
    [InlineData("{\"prompt\":\"  \"}")]
    [InlineData("{\"prompt\":")]
    public async Task A_tool_cannot_change_the_destination_or_fill_in_a_broken_request(string arguments)
    {
        var model = new Model(new ToolCallStart("a", "generate_image"), new ToolCallArgsDelta("a", arguments), new ToolCallEnd("a"), new Stop(StopReason.ToolUse));
        var local = new ImageServer([]);
        await Assert.ThrowsAsync<ProviderException>(() => CollectAsync(WithRenderer(model, local), Ask));
        Assert.Empty(local.Prompts);
    }

    [Fact]
    public async Task Broken_refused_parallel_and_partial_calls_do_not_draw()
    {
        var start = new ToolCallStart("a", "generate_image");
        var part = new ToolCallArgsDelta("a", "{\"prompt\":\"valid\"}");
        var end = new ToolCallEnd("a");
        var finished = new Stop(StopReason.ToolUse);
        var local = new ImageServer([]);
        foreach (Model model in new Model[]
        {
            new(start, part, end),
            new(start, part, finished),
            new(start, part, new ToolCallEnd("b"), finished),
            new(start, part, end, start, part, end, finished),
            new(start, part, end, new ToolCallStart("b", "shell"), new ToolCallEnd("b"), finished),
            new(start, part, end, new Stop(StopReason.MaxTokens)),
            new(new TextDelta("Image created!"), new Stop(StopReason.EndTurn)),
        })
        {
            await Assert.ThrowsAsync<ProviderException>(() => CollectAsync(WithRenderer(model, local), Ask));
        }

        var refused = new Model(start, part, end, new TextDelta("Declined."), new Stop(StopReason.Refusal));
        Assert.Equal([new TextDelta("Declined."), new Stop(StopReason.Refusal)], await CollectAsync(WithRenderer(refused, local), Ask));
        Assert.Empty(local.Prompts);
    }

    [Fact]
    public async Task The_model_can_choose_text_when_an_image_is_optional()
    {
        var model = new Model(new TextDelta("Try a landscape format."), new Stop(StopReason.EndTurn));
        var local = new ImageServer([]);
        var provider = WithRenderer(model, local);
        var choice = Ask.WithImages(Local with { Required = false });
        List<ModelEvent> answer = await CollectAsync(provider, choice);
        Assert.Equal("generate_image", Assert.Single(model.Request!.Tools).Name);
        Assert.Equal([new TextDelta("Try a landscape format."), new Stop(StopReason.EndTurn)], answer);
        Assert.Equal(answer, await CollectAsync(provider, Ask.WithImages(null)));
        Assert.Empty(model.Request!.Tools);
        Assert.Empty(local.Prompts);
    }

    [Fact]
    public async Task Native_images_respect_limits_and_never_retry_on_a_different_renderer()
    {
        var local = new ImageServer([]);
        var native = Ask.WithImages(Local with { OpenAiModel = "gpt-image-2" });
        var model = new Model(new TextDelta("Done."), new Stop(StopReason.EndTurn));
        var provider = WithRenderer(model, local);
        await Assert.ThrowsAsync<ProviderException>(() => CollectAsync(provider, native, OpenAi));
        Assert.Empty(model.Request!.Tools);
        Assert.Equal(native.ImageToolForTurn(), model.Request.ImageToolForTurn());
        var limits = new UsageLimitStore(_folder);
        limits.Set(null, 1_000_000_000_000);
        var capped = new Model(new Stop(StopReason.EndTurn));
        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => CollectAsync(WithRenderer(capped, local), native, OpenAi));
        Assert.Equal(ErrorCodes.SpendLimitReached, refused.Code);
        Assert.Null(capped.Request);
        Assert.Empty(local.Prompts);
    }

    private ChatImageProvider WithRenderer(Model model, ImageServer local) =>
        new(model, new StudioService(local, _ => local, new UsageLimitStore(_folder), TimeProvider.System));

    private static async Task<List<ModelEvent>> CollectAsync(ChatImageProvider provider, ModelRequest request, ProviderProfile? profile = null)
    {
        var events = new List<ModelEvent>();
        await foreach (ModelEvent item in provider.StreamAsync(request, profile ?? ProviderProfile.LocalDefault, Ct))
        {
            events.Add(item);
        }

        return events;
    }

    private sealed class Model(params ModelEvent[] events) : IModelProvider<ModelRequest, ModelEvent>
    {
        public ModelRequest? Request { get; private set; }

        public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Request = request;
            await Task.CompletedTask;
            foreach (ModelEvent item in events)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }
        }
    }

    private sealed class ImageServer(byte[] png) : IEgressClient
    {
        public List<string> Prompts { get; } = [];

        public Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
        {
            Assert.Equal("http://127.0.0.1:7860/sdapi/v1/txt2img", request.Uri.AbsoluteUri);
            Assert.Empty(request.SecretHeaders);
            using JsonDocument document = JsonDocument.Parse(request.Body!.Value);
            Prompts.Add(document.RootElement.GetProperty("prompt").GetString()!);
            string body = "{\"images\":[\"" + Convert.ToBase64String(png) + "\"]}";
            return Task.FromResult(new EgressResponse(200, [], new MemoryStream(Encoding.UTF8.GetBytes(body)), new MemoryStream()));
        }
    }
}
