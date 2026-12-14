using Ag1.Domain.Providers;
using Ag1.Testing.Providers;

namespace Ag1.Scenarios.Tests.Providers.EndToEnd;

/// <summary>
/// The committed <c>end-to-end/s1</c> fixtures (plan revision 68, design notes C5): for each
/// protocol, the files on disk are exactly the streams <see cref="SseScript"/> writes from <see cref="S1Script"/>.
/// Set <c>AG1S_UPDATE_FIXTURES=1</c> to write them.
/// </summary>
public sealed class S1FixtureTests
{
    [Theory]
    [InlineData(ProviderProtocol.Anthropic)]
    [InlineData(ProviderProtocol.OpenAiCompat)]
    public void The_committed_streams_are_the_ones_written_from_the_script(ProviderProtocol protocol)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("AG1S_UPDATE_FIXTURES"), "1", StringComparison.Ordinal))
        {
            EndToEndFixtures.WriteTo(protocol, S1Script.Name, S1Script.Answers);
        }

        IReadOnlyList<string> streams = EndToEndFixtures.Render(protocol, S1Script.Answers);

        Assert.Equal(Enumerable.Range(0, streams.Count).Select(EndToEndFixtures.FileName), EndToEndFixtures.FileNames(protocol, S1Script.Name), StringComparer.Ordinal);
        Assert.Equal(streams, EndToEndFixtures.Read(protocol, S1Script.Name), StringComparer.Ordinal);
        Assert.Single(streams, static stream => stream.Contains(EndToEndFixtures.Receipts, StringComparison.Ordinal));
    }
}
