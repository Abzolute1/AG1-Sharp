using Ag1.Domain.Providers;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.Providers.EndToEnd;

/// <summary>
/// The committed <c>end-to-end/first-turn</c> fixtures (plan revision 68, design notes C5):
/// for each protocol, the files on disk are exactly the streams <see cref="SseScript"/> writes from
/// <see cref="FirstTurnScript"/>. Set <c>AG1S_UPDATE_FIXTURES=1</c> to write them.
/// </summary>
public sealed class FirstTurnFixtureTests
{
    [Theory]
    [InlineData(ProviderProtocol.Anthropic)]
    [InlineData(ProviderProtocol.OpenAiCompat)]
    public void The_committed_streams_are_the_ones_written_from_the_script(ProviderProtocol protocol)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("AG1S_UPDATE_FIXTURES"), "1", StringComparison.Ordinal))
        {
            EndToEndFixtures.WriteTo(protocol, FirstTurnScript.Name, FirstTurnScript.Answers);
        }

        IReadOnlyList<string> streams = EndToEndFixtures.Render(protocol, FirstTurnScript.Answers);

        Assert.Equal(Enumerable.Range(0, streams.Count).Select(EndToEndFixtures.FileName), EndToEndFixtures.FileNames(protocol, FirstTurnScript.Name), StringComparer.Ordinal);
        Assert.Equal(streams, EndToEndFixtures.Read(protocol, FirstTurnScript.Name), StringComparer.Ordinal);
    }
}
