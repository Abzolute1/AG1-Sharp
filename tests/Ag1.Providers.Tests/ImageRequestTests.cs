using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Providers.Gemini;
using Ag1.Providers.OpenAi;
using Ag1.Providers.OpenAiResponses;

namespace Ag1.Providers.Tests;

/// <summary>
/// Images a user attached (images of 2026-12-04, D-P8-75), in each wire's own documented form: Anthropic's base64 image block, the
/// OpenAI-compatible <c>image_url</c> part that llama.cpp's server takes too, the Responses wire's <c>input_image</c>, and Gemini's
/// <c>inlineData</c>; each before the words. An image whose bytes were not filled is its stated placeholder, never nothing; and a
/// message without images is written exactly as before.
/// </summary>
public sealed class ImageRequestTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private static readonly ProviderProfile Responses = new("openai", ProviderProtocol.OpenAiResponses, new Uri("https://api.openai.com"), "gpt-5", 400_000, 128_000, SecretRef: "openai");

    private static readonly ProviderProfile Gemini = new("gemini", ProviderProtocol.Gemini, new Uri("https://generativelanguage.googleapis.com/v1beta"), "gemini-3-pro-preview", 1_048_576, 65_536, SecretRef: "gemini");

    private static ImagePart Image(bool filled = true) =>
        new ImagePart("shot.png", "image/png", Sha256Digest.Compute(Png), 640, 480).Filled(filled ? Png : ReadOnlyMemory<byte>.Empty);

    private static ModelRequest Request(params ImagePart[] images) =>
        new("system", [new UserMessage("What is in this picture?", images), new TailMessage("state")], [], 1_000, ModelEffort.None);

    private static JsonElement User(byte[] body, string list)
    {
        using JsonDocument document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty(list).EnumerateArray().First(static item => !item.TryGetProperty("role", out JsonElement role) || string.Equals(role.GetString(), "user", StringComparison.Ordinal)).Clone();
    }

    [Fact]
    public void Anthropic_sends_an_image_as_a_base64_image_block_before_the_words()
    {
        JsonElement user = User(AnthropicRequest.Body(Request(Image()), ProviderProfile.AnthropicDefault), "messages");

        JsonElement[] content = [.. user.GetProperty("content").EnumerateArray()];
        Assert.Equal("user", user.GetProperty("role").GetString());
        Assert.Equal("image", content[0].GetProperty("type").GetString());
        JsonElement source = content[0].GetProperty("source");
        Assert.Equal("base64", source.GetProperty("type").GetString());
        Assert.Equal("image/png", source.GetProperty("media_type").GetString());
        Assert.Equal(Convert.ToBase64String(Png), source.GetProperty("data").GetString());
        Assert.Equal("What is in this picture?", content[1].GetProperty("text").GetString());
        Assert.False(content[0].TryGetProperty("cache_control", out _));
    }

    [Fact]
    public void The_OpenAI_compatible_wire_sends_an_image_as_an_image_url_part_with_a_data_address()
    {
        JsonElement user = User(OpenAiRequest.Body(Request(Image()), ProviderProfile.LocalDefault), "messages");

        JsonElement[] content = [.. user.GetProperty("content").EnumerateArray()];
        Assert.Equal("image_url", content[0].GetProperty("type").GetString());
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(Png), content[0].GetProperty("image_url").GetProperty("url").GetString());
        Assert.Equal("text", content[1].GetProperty("type").GetString());
        Assert.Equal("What is in this picture?", content[1].GetProperty("text").GetString());
    }

    [Fact]
    public void The_Responses_wire_sends_an_image_as_an_input_image_before_the_input_text()
    {
        JsonElement user = User(ResponsesRequest.Body(Request(Image()), Responses), "input");

        JsonElement[] content = [.. user.GetProperty("content").EnumerateArray()];
        Assert.Equal("input_image", content[0].GetProperty("type").GetString());
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(Png), content[0].GetProperty("image_url").GetString());
        Assert.Equal("auto", content[0].GetProperty("detail").GetString());
        Assert.Equal("input_text", content[1].GetProperty("type").GetString());
        Assert.Equal("What is in this picture?", content[1].GetProperty("text").GetString());
    }

    [Fact]
    public void Gemini_sends_an_image_as_inline_data_before_the_words()
    {
        JsonElement user = User(GeminiRequest.Body(Request(Image()), Gemini), "contents");

        JsonElement[] parts = [.. user.GetProperty("parts").EnumerateArray()];
        Assert.Equal("user", user.GetProperty("role").GetString());
        JsonElement inline = parts[0].GetProperty("inlineData");
        Assert.Equal("image/png", inline.GetProperty("mimeType").GetString());
        Assert.Equal(Convert.ToBase64String(Png), inline.GetProperty("data").GetString());
        Assert.Equal("What is in this picture?", parts[1].GetProperty("text").GetString());
    }

    [Fact]
    public void An_image_whose_bytes_were_not_filled_goes_as_its_stated_placeholder_on_every_wire()
    {
        string placeholder = ImageWords.Placeholder(Image(filled: false));
        ModelRequest request = Request(Image(filled: false));

        foreach (byte[] body in new[]
        {
            AnthropicRequest.Body(request, ProviderProfile.AnthropicDefault),
            OpenAiRequest.Body(request, ProviderProfile.LocalDefault),
            ResponsesRequest.Body(request, Responses),
            GeminiRequest.Body(request, Gemini),
        })
        {
            string text = System.Text.Encoding.UTF8.GetString(body);
            Assert.Contains(JsonEncodedText.Encode(placeholder).ToString(), text, StringComparison.Ordinal);
            Assert.DoesNotContain("base64", text, StringComparison.Ordinal);
        }

        Assert.StartsWith("[An image was attached here (shot.png, 640x480 pixels).", placeholder, StringComparison.Ordinal);
    }

    [Fact]
    public void A_message_without_images_is_written_as_before()
    {
        var plain = new ModelRequest("system", [new UserMessage("Hello"), new TailMessage("state")], [], 1_000, ModelEffort.None);
        var none = new ModelRequest("system", [new UserMessage("Hello", null), new TailMessage("state")], [], 1_000, ModelEffort.None);

        Assert.Equal(AnthropicRequest.Body(plain, ProviderProfile.AnthropicDefault), AnthropicRequest.Body(none, ProviderProfile.AnthropicDefault));
        Assert.Equal(ModelCodec.EncodeMessage(new UserMessage("Hello")), ModelCodec.EncodeMessage(new UserMessage("Hello", null)));
        Assert.DoesNotContain("images", System.Text.Encoding.UTF8.GetString(ModelCodec.EncodeMessage(new UserMessage("Hello"))), StringComparison.Ordinal);
        using JsonDocument openAi = JsonDocument.Parse(OpenAiRequest.Body(plain, ProviderProfile.LocalDefault));
        Assert.Equal(JsonValueKind.String, openAi.RootElement.GetProperty("messages").EnumerateArray().First(static message => string.Equals(message.GetProperty("role").GetString(), "user", StringComparison.Ordinal)).GetProperty("content").ValueKind);
    }

    [Fact]
    public void A_stored_message_names_its_images_by_reference_and_never_holds_their_bytes()
    {
        byte[] stored = ModelCodec.EncodeMessage(new UserMessage("Look", [Image()]));
        string json = System.Text.Encoding.UTF8.GetString(stored);

        Assert.Contains(Sha256Digest.Compute(Png).ToString(), json, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(Png), json, StringComparison.Ordinal);
        var read = (UserMessage)ModelCodec.DecodeMessage(stored);
        ImagePart image = Assert.Single(read.Images!);
        Assert.Equal(("shot.png", "image/png", 640, 480), (image.Name, image.MediaType, image.Width, image.Height));
        Assert.True(image.Bytes().IsEmpty);
    }
}
