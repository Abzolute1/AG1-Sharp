using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Providers;
using Ag1.Providers.Anthropic;
using Ag1.Testing;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.Anthropic;

/// <summary>
/// Conformance of the Anthropic adapter (design spec AC-5.01, AC-5.03 and AC-5.04 for this protocol; plan revision 62,
/// design notes C4 and C7): every fixture maps to the neutral events stated beside it, the
/// same whether it arrives whole or in 1-byte, 7-byte or seeded random chunks; a stream without its terminal event ends
/// with exactly one <see cref="Error"/> of class External and no <see cref="Stop"/>.
/// </summary>
public sealed class ConformanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Fixtures()
    {
        var data = new TheoryData<string, string>();
        foreach (string path in Directory.GetFiles(RepositoryPaths.Fixture("providers", "anthropic"), "*.sse").Order(StringComparer.Ordinal))
        {
            foreach (string delivery in (string[])["whole", "1", "7", "random"])
            {
                data.Add(Path.GetFileNameWithoutExtension(path), delivery);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task Every_fixture_maps_to_its_stated_events_however_it_is_chunked(string name, string delivery)
    {
        string path = RepositoryPaths.Fixture("providers", "anthropic", name + ".sse");
        using JsonDocument expected = JsonDocument.Parse(await File.ReadAllTextAsync(path[..^4] + ".model-events.json", Ct));
        var random = new SeededRandomSource(20261120);
        Func<int> chunks = delivery switch
        {
            "whole" => static () => int.MaxValue,
            "random" => () => random.NextInt(1, 300),
            _ => () => int.Parse(delivery, System.Globalization.CultureInfo.InvariantCulture),
        };

        (List<ModelEvent> events, int ignored) = await ReadAsync(await File.ReadAllBytesAsync(path, Ct), chunks);

        IReadOnlyList<ModelEvent> stated = ModelCodec.DecodeEvents(Encoding.UTF8.GetBytes(expected.RootElement.GetProperty("events").GetRawText()));
        Assert.Equal(stated, events);
        Assert.Equal(expected.RootElement.GetProperty("ignored").GetInt32(), ignored);
    }

    [Fact]
    public void Every_anthropic_fixture_states_its_model_events_and_there_are_at_least_25()
    {
        string[] streams = Directory.GetFiles(RepositoryPaths.Fixture("providers", "anthropic"), "*.sse");

        Assert.True(streams.Length >= 25, $"{streams.Length} fixtures");
        Assert.All(streams, static stream => Assert.True(File.Exists(stream[..^4] + ".model-events.json"), stream));
    }

    [Fact]
    public async Task A_stream_without_its_terminal_event_ends_with_one_external_error_and_no_stop()
    {
        // AC-5.04: each truncated fixture, and the stream of a complete answer cut at every byte before message_stop.
        byte[] whole = await File.ReadAllBytesAsync(RepositoryPaths.Fixture("providers", "anthropic", "tool-single.sse"), Ct);
        int stop = Encoding.UTF8.GetString(whole).IndexOf("event: message_stop", StringComparison.Ordinal);
        for (int cut = 0; cut < stop; cut++)
        {
            (List<ModelEvent> events, _) = await ReadAsync(whole[..cut], static () => int.MaxValue);

            Assert.Single(events.OfType<Error>());
            Assert.Equal(new Error(Ag1.Domain.Errors.ErrorClass.External, "AG1-PRV-010"), events[^1]);
            Assert.Empty(events.OfType<Stop>());
        }
    }

    internal static async Task<(List<ModelEvent> Events, int Ignored)> ReadAsync(byte[] stream, Func<int> chunks)
    {
        var request = new ModelRequest("s", [new UserMessage("tail")], [], 1_000, ModelEffort.None);
        ScriptedEgress egress = ScriptedEgress.Serving(stream, chunks);
        var events = new List<ModelEvent>();
        await using var reader = new ProviderStream(egress, AnthropicRequest.Build(request, ProviderProfile.AnthropicDefault), new AnthropicEvents(), ProviderProfile.AnthropicDefault, new FakeTimeProvider(), Ct);
        while (await reader.NextAsync() is { } next)
        {
            // The digest of the body that left comes first; the fixtures state the answer (V15).
            if (next is not RequestSent)
            {
                events.Add(next);
            }
        }

        return (events, reader.Ignored);
    }
}
