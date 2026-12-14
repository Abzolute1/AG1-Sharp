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
/// The preview's picture in a tool's result (plan revision 183, row D-P8-106), on each wire: Anthropic carries it inside the
/// <c>tool_result</c>, its text first; the OpenAI-compatible wire (llama.cpp with a projector too), the Responses wire and Gemini keep each
/// result's text and send the pictures right after the run of results, in one message of the user's role whose words are the harness's,
/// naming the calls and saying the picture is untrusted and not the user's; a picture with no bytes, for a model that cannot see, is said
/// in its result's words; and a conversation without pictures is written exactly as before.
/// </summary>
public sealed class ToolPictureRequestTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 4, 5, 6];

    private static readonly ProviderProfile Responses = new("openai", ProviderProtocol.OpenAiResponses, new Uri("https://api.openai.com"), "gpt-5", 400_000, 128_000, SecretRef: "openai");

    private static readonly ProviderProfile Gemini = new("gemini", ProviderProtocol.Gemini, new Uri("https://generativelanguage.googleapis.com/v1beta"), "gemini-3-pro-preview", 1_048_576, 65_536, SecretRef: "gemini");

    private static ImagePart Picture(bool filled = true) =>
        new ImagePart("home.html.png", "image/png", Sha256Digest.Compute(Png), 1280, 800).Filled(filled ? Png : ReadOnlyMemory<byte>.Empty);

    private static ModelRequest Request(ImagePart? picture) => new(
        "system",
        [
            new UserMessage("Check the home mockup."),
            new AssistantMessage([new ToolCallBlock("c1", "preview", """{"action":"picture","frame":"home.html"}"""), new ToolCallBlock("c2", "read", """{"path":"a.txt"}""")]),
            new ToolResultMessage("c1", "A picture of the frame home.html.", IsError: false, picture is null ? null : [picture]),
            new ToolResultMessage("c2", "hello", IsError: false),
            new TailMessage("state"),
        ],
        [],
        1_000,
        ModelEffort.None);

    private static JsonElement[] Items(byte[] body, string list)
    {
        using JsonDocument document = JsonDocument.Parse(body);
        return [.. document.RootElement.GetProperty(list).EnumerateArray().Select(static item => item.Clone())];
    }

    [Fact]
    public void Anthropic_carries_the_picture_inside_the_tool_result_after_its_text()
    {
        JsonElement[] messages = Items(AnthropicRequest.Body(Request(Picture()), ProviderProfile.AnthropicDefault), "messages");

        JsonElement results = messages.Last(static message => string.Equals(message.GetProperty("role").GetString(), "user", StringComparison.Ordinal) && string.Equals(message.GetProperty("content")[0].GetProperty("type").GetString(), "tool_result", StringComparison.Ordinal));
        JsonElement first = results.GetProperty("content")[0];
        JsonElement[] content = [.. first.GetProperty("content").EnumerateArray()];
        Assert.Equal("c1", first.GetProperty("tool_use_id").GetString());
        Assert.Equal(("text", "A picture of the frame home.html."), (content[0].GetProperty("type").GetString(), content[0].GetProperty("text").GetString()));
        Assert.Equal("image", content[1].GetProperty("type").GetString());
        Assert.Equal(Convert.ToBase64String(Png), content[1].GetProperty("source").GetProperty("data").GetString());
        Assert.Equal("hello", results.GetProperty("content")[1].GetProperty("content").GetString());
    }

    [Fact]
    public void The_OpenAI_compatible_wire_keeps_the_tool_messages_text_and_sends_the_picture_after_them_as_the_harnesss()
    {
        JsonElement[] messages = Items(OpenAiRequest.Body(Request(Picture()), ProviderProfile.LocalDefault), "messages");

        string[] roles = [.. messages.Select(static message => message.GetProperty("role").GetString()!)];
        Assert.Equal(["system", "user", "assistant", "tool", "tool", "user", "user"], roles);
        Assert.Equal("A picture of the frame home.html.", messages[3].GetProperty("content").GetString());
        JsonElement[] content = [.. messages[5].GetProperty("content").EnumerateArray()];
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(Png), content[0].GetProperty("image_url").GetProperty("url").GetString());
        Assert.Equal(ImageWords.PicturesFollow(["c1"]), content[1].GetProperty("text").GetString());
        Assert.Contains("untrusted", content[1].GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Contains("not the user's words", content[1].GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_Responses_wire_sends_the_picture_after_the_function_outputs()
    {
        JsonElement[] input = Items(ResponsesRequest.Body(Request(Picture()), Responses), "input");

        int output = Array.FindLastIndex(input, static item => item.TryGetProperty("type", out JsonElement type) && string.Equals(type.GetString(), "function_call_output", StringComparison.Ordinal));
        Assert.Equal("A picture of the frame home.html.", input[output - 1].GetProperty("output").GetString());
        JsonElement[] content = [.. input[output + 1].GetProperty("content").EnumerateArray()];
        Assert.Equal("user", input[output + 1].GetProperty("role").GetString());
        Assert.Equal("input_image", content[0].GetProperty("type").GetString());
        Assert.Equal(ImageWords.PicturesFollow(["c1"]), content[1].GetProperty("text").GetString());
    }

    [Fact]
    public void Gemini_sends_the_picture_in_the_results_turn_after_the_function_responses()
    {
        using JsonDocument document = JsonDocument.Parse(GeminiRequest.Body(Request(Picture()), Gemini));
        JsonElement[] contents = [.. document.RootElement.GetProperty("contents").EnumerateArray()];

        JsonElement[] parts = [.. contents[2].GetProperty("parts").EnumerateArray()];
        Assert.Equal("user", contents[2].GetProperty("role").GetString());
        Assert.True(parts[0].TryGetProperty("functionResponse", out _));
        Assert.True(parts[1].TryGetProperty("functionResponse", out _));
        Assert.Equal(Convert.ToBase64String(Png), parts[2].GetProperty("inlineData").GetProperty("data").GetString());
        Assert.Equal(ImageWords.PicturesFollow(["c1"]), parts[3].GetProperty("text").GetString());
    }

    [Fact]
    public void A_picture_with_no_bytes_is_said_in_its_results_words_on_every_wire()
    {
        ModelRequest request = Request(Picture(filled: false));
        string said = ImageWords.PicturePlaceholder(Picture());

        Assert.Contains(said, System.Text.Encoding.UTF8.GetString(AnthropicRequest.Body(request, ProviderProfile.AnthropicDefault)), StringComparison.Ordinal);
        foreach (byte[] body in new[] { OpenAiRequest.Body(request, ProviderProfile.LocalDefault), ResponsesRequest.Body(request, Responses), GeminiRequest.Body(request, Gemini) })
        {
            string text = System.Text.Encoding.UTF8.GetString(body);
            Assert.Contains(JsonEncodedText.Encode(said).ToString(), text, StringComparison.Ordinal);
            Assert.DoesNotContain("the picture above", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_conversation_without_pictures_is_written_as_before()
    {
        ModelRequest plain = Request(null);
        ModelRequest empty = plain with { Messages = [.. plain.Messages.Select(static message => message is ToolResultMessage result ? result with { Images = null } : message)] };

        Assert.Equal(AnthropicRequest.Body(plain, ProviderProfile.AnthropicDefault), AnthropicRequest.Body(empty, ProviderProfile.AnthropicDefault));
        Assert.DoesNotContain("\"images\"", System.Text.Encoding.UTF8.GetString(ModelCodec.EncodeMessage(plain.Messages[2])), StringComparison.Ordinal);
        Assert.Contains("\"images\"", System.Text.Encoding.UTF8.GetString(ModelCodec.EncodeMessage(Request(Picture()).Messages[2])), StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(Png), System.Text.Encoding.UTF8.GetString(ModelCodec.EncodeMessage(Request(Picture()).Messages[2])), StringComparison.Ordinal);
    }
}
