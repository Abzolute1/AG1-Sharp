using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;
using Ag1.Providers.Anthropic;
using Ag1.Providers.OpenAi;

namespace Ag1.Kernel.Tests.Context.Properties;

/// <summary>
/// Audit 2026-12-02, V13: estimates anchored to what the provider counted. Sessions of dense text — CJK, base64, minified JSON — are counted
/// by a tokenizer that writes a token for every unit of a dense script and four characters of ASCII to a token, about three times what a
/// third of the units says. Every request is estimated at no less than that count less the margin it was compiled with; an anchored
/// estimate errs less, in all, than the same estimate without its anchor; and the calibration follows the text past the old bound of 2.
/// </summary>
public sealed class AnchoredEstimateTests
{
    [Theory]
    [InlineData(ProviderProtocol.OpenAiCompat, 11)]
    [InlineData(ProviderProtocol.Anthropic, 12)]
    [InlineData(ProviderProtocol.OpenAiCompat, 13)]
    public void Over_a_session_of_dense_text_every_estimate_is_within_the_margin_of_what_the_provider_counts(ProviderProtocol protocol, int seed)
    {
        var dice = new SessionDice(seed);
        KernelOptions options = Simulation.OptionsFor(120_000, 4_096, protocol) with { CalibrateTokens = true };
        var simulation = new Simulation(options) { Counter = request => Count(options.Provider, request) };
        int anchored = 0;
        long anchoredError = 0, rawError = 0;
        for (int turn = 0; turn < 6; turn++)
        {
            simulation.Prompt($"Turn {turn}: " + Dense(dice, dice.Next(200, 1_500)));
            for (int request = 0; request < 4; request++)
            {
                CompiledContext compiled = simulation.Compile(new ContextTail(SessionMode.Interactive, Tainted: false, []));
                long actual = Count(options.Provider, compiled.Request);
                long estimate = compiled.Compiled.Stats.EstimatedTokens;
                long correction = compiled.Compiled.Compile!.Correction ?? 0;
                Assert.True(actual <= estimate + compiled.Memory.Margin, string.Create(CultureInfo.InvariantCulture, $"turn {turn}, request {request + 1}: estimated {estimate} (corrected by {correction}), counted {actual}, margin {compiled.Memory.Margin}"));
                if (correction != 0)
                {
                    anchored++;
                    anchoredError += Math.Abs(actual - estimate);
                    rawError += Math.Abs(actual - (estimate - correction));
                }

                simulation.Send(compiled);
                using JsonDocument read = JsonDocument.Parse("""{"path":"dense.txt"}""");
                ToolCallBlock call = new("c" + turn.ToString(CultureInfo.InvariantCulture) + "_" + request.ToString(CultureInfo.InvariantCulture), "read", read.RootElement.Clone());
                bool last = request == 3;
                simulation.Answer(new AssistantMessage(last ? [new TextBlock("Done.")] : [new TextBlock("Reading."), call]), last ? [] : [call], _ => (Dense(dice, dice.Next(500, 3_000)), false));
                if (last)
                {
                    break;
                }
            }

            simulation.EndTurn();
        }

        Assert.True(anchored > 0, "no estimate was anchored");
        Assert.True(anchoredError < rawError, string.Create(CultureInfo.InvariantCulture, $"anchored estimates erred by {anchoredError} tokens in all, the same without their anchors by {rawError}"));
    }

    [Fact]
    public void A_session_of_dense_text_takes_the_calibration_past_the_bound_it_had_and_the_scaled_estimate_with_it()
    {
        // P3's seven tools, so that the head, which is ASCII, weighs little against what the session reads.
        KernelOptions options = Simulation.OptionsFor(400_000, 4_096, ProviderProtocol.OpenAiCompat) with { CalibrateTokens = true };
        var simulation = new Simulation(options, Support.SurfaceCatalog.OfP3()) { Counter = request => Count(options.Provider, request) };
        simulation.Prompt("Read the notes.");
        for (int request = 0; request < 20; request++)
        {
            simulation.Send(simulation.Compile(new ContextTail(SessionMode.Interactive, Tainted: false, [])));
            using JsonDocument read = JsonDocument.Parse("""{"path":"notes.txt"}""");
            ToolCallBlock call = new("n" + request.ToString(CultureInfo.InvariantCulture), "read", read.RootElement.Clone());
            simulation.Answer(new AssistantMessage([call]), [call], _ => (string.Concat(Enumerable.Repeat("設定ファイルの値が変わりました。", 250)), false));
        }

        // Under the bound of 2 the average stopped there whatever the text counted (audit 2026-12-02, V13).
        Assert.True(simulation.Record.Calibration.Average > 2m, string.Create(CultureInfo.InvariantCulture, $"the calibration stopped at {simulation.Record.Calibration.Average}"));
        CompiledContext next = simulation.Compile(new ContextTail(SessionMode.Interactive, Tainted: false, []));
        Assert.True(Count(options.Provider, next.Request) <= next.Compiled.Stats.EstimatedTokens + next.Memory.Margin);
    }

    /// <summary>Text of about <paramref name="units"/> UTF-16 units: CJK, base64 and minified JSON in turn, with some plain words.</summary>
    private static string Dense(SessionDice dice, int units)
    {
        var text = new StringBuilder(units + 64);
        while (text.Length < units)
        {
            text.Append(dice.Next(0, 4) switch
            {
                0 => "日本語のテキストを読み込みました。設定ファイルの値が変わりました。",
                1 => Convert.ToBase64String(Encoding.UTF8.GetBytes(text.Length.ToString(CultureInfo.InvariantCulture) + "binary-ish payload")),
                2 => """{"k":[1,2,3],"v":{"a":"b","c":[true,false,null]},"n":-12.5e3}""",
                _ => "plain words in between ",
            });
        }

        return text.ToString();
    }

    /// <summary>
    /// The provider's count of <paramref name="request"/>: of every string its wire's body carries for the model, a token for each unit of a
    /// script outside ASCII, one for each three characters of base64 or JSON punctuation, and one for four other ASCII characters.
    /// </summary>
    private static int Count(ProviderProfile profile, ModelRequest request)
    {
        byte[] body = profile.Protocol == ProviderProtocol.Anthropic ? AnthropicRequest.Body(request, profile) : OpenAiRequest.Body(request, profile);
        using JsonDocument parsed = JsonDocument.Parse(body);
        double tokens = 0;
        foreach (string member in new[] { "system", "tools", "messages" })
        {
            if (parsed.RootElement.TryGetProperty(member, out JsonElement value))
            {
                tokens += Tokens(value, member);
            }
        }

        return (int)Math.Ceiling(tokens);
    }

    private static double Tokens(JsonElement element, string name) => element.ValueKind switch
    {
        JsonValueKind.String when name is not ("role" or "type" or "signature" or "clear_at") => element.GetString()!.Sum(static c => c > 127 ? 1.0 : char.IsAsciiLetterOrDigit(c) || c == ' ' ? 0.25 : 0.34),
        JsonValueKind.Object when name is "input" => element.GetRawText().Length * 0.34,
        JsonValueKind.Object => element.EnumerateObject().Sum(static property => Tokens(property.Value, property.Name)),
        JsonValueKind.Array => element.EnumerateArray().Sum(item => Tokens(item, name)),
        _ => 0,
    };
}
