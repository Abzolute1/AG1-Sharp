using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAi;

namespace Ag1.Providers.Tests.OpenAi;

/// <summary>
/// Qwen 4 on llama.cpp (2026-12-04, D-P8-94): every level of its template goes on the wire as the template's word, Off as
/// <c>off</c>, and only a request that sends Off carries the card's non-thinking sampling; any other level's request is byte for byte
/// the request of a wire without that sampling, so no recorded request changes.
/// </summary>
public sealed class OffSamplingWireTests
{
    private static readonly WireSampling NonThinking = new(0.7, 0.8, 20);
    private static readonly ReasoningWire Qwen4 = new("reasoning_effort", ["none", "low", "high", "xhigh"], OffWord: "off", OffSampling: NonThinking);
    private static readonly ProviderProfile Local = new("local-llamacpp-8080", ProviderProtocol.OpenAiCompat, new Uri("http://127.0.0.1:8080"), "local", 131_072, 8_192, Local: true, Reasoning: Qwen4);

    [Theory]
    [InlineData(ModelEffort.Off, "off")]
    [InlineData(ModelEffort.Low, "low")]
    [InlineData(ModelEffort.High, "high")]
    [InlineData(ModelEffort.XHigh, "xhigh")]
    public void Each_level_goes_as_the_templates_word(ModelEffort effort, string word)
    {
        using JsonDocument body = JsonDocument.Parse(Body(Local, effort));

        Assert.Equal(word, body.RootElement.GetProperty("reasoning_effort").GetString());
    }

    [Fact]
    public void Off_carries_the_cards_non_thinking_sampling_after_the_level()
    {
        using JsonDocument body = JsonDocument.Parse(Body(Local, ModelEffort.Off));

        Assert.Equal(0.7, body.RootElement.GetProperty("temperature").GetDouble());
        Assert.Equal(0.8, body.RootElement.GetProperty("top_p").GetDouble());
        Assert.Equal(20, body.RootElement.GetProperty("top_k").GetInt32());
        Assert.False(body.RootElement.TryGetProperty("presence_penalty", out _));
        Assert.False(body.RootElement.TryGetProperty("min_p", out _));
        Assert.Equal(["reasoning_effort", "temperature", "top_p", "top_k"], body.RootElement.EnumerateObject().Select(static member => member.Name).TakeLast(4), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(ModelEffort.Low)]
    [InlineData(ModelEffort.High)]
    [InlineData(ModelEffort.XHigh)]
    [InlineData(ModelEffort.None)]
    public void Any_other_level_is_byte_for_byte_the_request_without_sampling(ModelEffort effort)
    {
        ProviderProfile without = Local with { Reasoning = Qwen4 with { OffSampling = null } };

        Assert.Equal(Body(without, effort), Body(Local, effort));
        Assert.DoesNotContain("temperature", System.Text.Encoding.UTF8.GetString(Body(Local, effort)), StringComparison.Ordinal);
    }

    [Fact]
    public void Off_of_a_model_whose_family_is_not_known_carries_no_sampling()
    {
        ProviderProfile unknown = Local with { Reasoning = Qwen4 with { OffSampling = null } };

        using JsonDocument body = JsonDocument.Parse(Body(unknown, ModelEffort.Off));

        Assert.Equal("off", body.RootElement.GetProperty("reasoning_effort").GetString());
        Assert.False(body.RootElement.TryGetProperty("temperature", out _));
        Assert.False(body.RootElement.TryGetProperty("top_p", out _));
        Assert.False(body.RootElement.TryGetProperty("top_k", out _));
    }

    [Fact]
    public void Off_that_the_wire_does_not_send_carries_no_sampling_either()
    {
        ProviderProfile noOff = Local with { Reasoning = new ReasoningWire("reasoning_effort", ["low", "high", "xhigh"], OffSampling: NonThinking) };

        string text = System.Text.Encoding.UTF8.GetString(Body(noOff, ModelEffort.Off));

        Assert.DoesNotContain("reasoning_effort", text, StringComparison.Ordinal);
        Assert.DoesNotContain("temperature", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_sampling_is_checked_and_part_of_the_wires_identity()
    {
        Assert.Null(Qwen4.Check());
        Assert.Null(Local.Check());
        Assert.NotNull((Qwen4 with { OffSampling = NonThinking with { Temperature = double.NaN } }).Check());
        Assert.NotNull((Qwen4 with { OffSampling = NonThinking with { TopP = 0 } }).Check());
        Assert.NotNull((Qwen4 with { OffSampling = NonThinking with { TopK = 0 } }).Check());
        Assert.NotEqual(Qwen4, Qwen4 with { OffSampling = null });
        Assert.Equal(Qwen4, Qwen4 with { OffSampling = new WireSampling(0.7, 0.8, 20) });
        Assert.Equal(Qwen4.GetHashCode(), (Qwen4 with { OffSampling = new WireSampling(0.7, 0.8, 20) }).GetHashCode());
    }

    private static byte[] Body(ProviderProfile profile, ModelEffort effort) =>
        OpenAiRequest.Body(new ModelRequest("sys", [new UserMessage("Quick answer.")], [], 4_096, effort), profile);
}
