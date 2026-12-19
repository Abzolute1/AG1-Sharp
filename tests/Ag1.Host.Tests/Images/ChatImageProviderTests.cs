using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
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
    public void A_name_collision_cannot_claim_the_hosts_prepared_image_function()
    {
        var imitation = new ToolDefinition(ImageTool.FunctionName, ImageTool.LocalFunction.Description, ImageTool.LocalFunction.InputSchema);
        var occupied = Ask with { Tools = [imitation] };
        Assert.Throws<Ag1Exception>(() => ChatImageTool.OfferLocal(occupied, true));
        Assert.Throws<Ag1Exception>(() => ChatImageTool.OfferLocal(occupied, false));
        var planned = Ask with { Tools = [ImageTool.LocalFunction] };
        Assert.Same(ImageTool.LocalFunction, Assert.Single(ChatImageTool.OfferLocal(planned, true).Tools));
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
        Assert.Equal("generate_image", model.Request.FunctionForTurn());
        Assert.Null(model.Request.ImageToolForTurn());
        Assert.Equal("A cow with wings of clouds", Assert.Single(local.Prompts));
        Assert.Equal(new Usage(21, 7), Assert.Single(events.OfType<Usage>()));
        Assert.Empty(events.OfType<ToolCallStart>());
        Assert.Empty(events.OfType<TextDelta>());
        Assert.IsType<ImageRendering>(events[^3]);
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

    [Fact]
    public async Task The_latest_verified_picture_is_a_reference_only_for_the_local_vision_model()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        var picture = new ConversationImageBody(AnswerPictures.ModelImage + "1", Sha256Digest.Compute(png), 512, 512, "image/png");
        var source = Assert.IsType<ImagePart>(ChatImageSource.From([picture]));
        var answer = new ConversationAnswerBody(1, "", false, "", false, [], StopReason.EndTurn, 0, 0, 0, Images: [picture]);
        var turn = new ConversationTurnBody(new TurnId(1), 1, "Draw a cow", false, [answer], TurnOutcome.EndTurn, 2);
        var page = new ConversationBody([turn], false);
        var message = Owner with { Prompt = "Give the cow cloud wings", Images = Local with { Source = source } };
        var tool = Assert.IsType<ImageTool>(ChatImageTool.ForMessage(owner: true, message));
        Assert.True(tool.Required);
        Assert.Equal(source, ChatImageEdit.Check(page, tool));
        Assert.Throws<Ag1Exception>(() => ChatImageEdit.Check(page with { Turns = [] }, tool));
        Assert.Throws<Ag1Exception>(() => ChatImageEdit.Check(page with { Turns = [turn with { Outcome = TurnOutcome.Failed }] }, tool));
        Assert.Throws<Ag1Exception>(() => ChatImageEdit.Check(page, tool with { Source = source with { Digest = Sha256Digest.Compute([1]) } }));
        var correction = message with { Prompt = "No, make their arm robotic", Attachments = ["portrait.png"] };
        Assert.Null(ChatImageTool.ForMessage(owner: true, correction));
        var attached = source with { Name = "portrait.png" };
        var fromUpload = Assert.IsType<ImageTool>(ChatImageTool.ForMessage(owner: true, correction, attached));
        Assert.Equal(attached, fromUpload.Source);
        var outfit = correction with { Prompt = "Make me have a flanell outfit, preserve my face and all other features" };
        var dressing = Assert.IsType<ImageTool>(ChatImageTool.ForMessage(owner: true, outfit, attached));
        Assert.Equal(attached, dressing.Source);
        Assert.StartsWith(outfit.Prompt, ChatImageTool.LocalRequest(dressing, "Red flannel shirt.").Prompt, StringComparison.Ordinal);
        Assert.Equal(outfit.Prompt, ChatImageTool.LocalRequest(dressing, new string('a', ImageStudio.MaxPrompt)).Prompt);
        Assert.True(fromUpload.Required);
        Assert.Null(ChatImageTool.ForMessage(owner: true, correction with { Prompt = "Describe this picture" }, attached));
        Assert.Null(ChatImageTool.ForMessage(owner: true, correction with { Attachments = ["a", "b"] }, attached));
        Assert.Null(ChatImageSource.From([picture, picture]));
        Assert.Null(ChatImageSource.From([picture with { Target = "photo.png" }]));
        Assert.Null(ChatImageSource.From([picture with { MediaType = "image/svg+xml" }]));
        Assert.Null(ChatImageTool.ForMessage(owner: true, message with { Prompt = "Create a new picture of the ocean" })!.Source);
        var local = new ImageServer(png, edit: true);
        var model = new Model(new ToolCallStart("a", "generate_image"), new ToolCallArgsDelta("a", "{\"prompt\":\"Cow with cloud wings\"}"),
            new ToolCallEnd("a"), new Stop(StopReason.ToolUse));
        List<ModelEvent> events = await CollectAsync(WithRenderer(model, local), Ask.WithImages(tool with { Source = source.Filled(png) }));
        Assert.Equal("Give the cow cloud wings\n\nCow with cloud wings", Assert.Single(local.Prompts));
        Assert.Null(model.Request!.ImageToolForTurn());
        ImagePart preview = Assert.Single(Assert.Single(model.Request.Messages.OfType<UserMessage>()).Images!);
        Assert.Equal(source.Digest, preview.Digest);
        Assert.True(preview.Bytes().IsEmpty);
        foreach (ProviderProfile other in new[] { OpenAi, OpenAi with { Local = true }, ProviderProfile.LocalDefault with { Local = false, Private = true } })
        {
            var external = new Model(new TextDelta("Declined"), new Stop(StopReason.Refusal));
            await CollectAsync(WithRenderer(external, local), Ask.WithImages(tool with { Source = source.Filled(png) }), other);
            Assert.Null(Assert.Single(external.Request!.Messages.OfType<UserMessage>()).Images);
        }

        Assert.Single(local.Prompts);
        Assert.IsType<ImageRendering>(events[0]);
        Assert.Single(events.OfType<ImageOutput>());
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

    private sealed class ImageServer(byte[] png, bool edit = false) : IEgressClient
    {
        public List<string> Prompts { get; } = [];

        public Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
        {
            if (request.Method is "GET")
            {
                Assert.True(edit);
                Assert.Null(request.Body);
                Assert.Empty(request.SecretHeaders);
                Assert.Equal("http://127.0.0.1:7860/sdcpp/v1/capabilities", request.Uri.AbsoluteUri);
                return Task.FromResult(new EgressResponse(404, [], new MemoryStream(), new MemoryStream()));
            }

            Assert.Equal("http://127.0.0.1:7860/sdapi/v1/" + (edit ? "img2img" : "txt2img"), request.Uri.AbsoluteUri);
            Assert.Empty(request.SecretHeaders);
            using JsonDocument document = JsonDocument.Parse(request.Body!.Value);
            Assert.Equal(edit, document.RootElement.TryGetProperty("init_images", out _));
            Assert.False(document.RootElement.TryGetProperty("mask", out _));
            Prompts.Add(document.RootElement.GetProperty("prompt").GetString()!);
            string body = "{\"images\":[\"" + Convert.ToBase64String(png) + "\"]}";
            return Task.FromResult(new EgressResponse(200, [], new MemoryStream(Encoding.UTF8.GetBytes(body)), new MemoryStream()));
        }
    }
}
