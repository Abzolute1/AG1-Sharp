using Ag1.Contracts.Events;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using FsCheck;
using FsCheck.Xunit;

namespace Ag1.Kernel.Tests.Providers.Tokens;

/// <summary>
/// A seed is a prior, not evidence (context pass 2B, on the Host's seed regression): whatever a local server's <c>/tokenize</c> answers for
/// the first message, however extreme, the first request of a session with a normal window is sent and answered. A seed from a small
/// sample keeps to contract 10's bounds; and a factor no provider's count stands behind never alone makes the gate refuse.
/// </summary>
public sealed class SeedSafetyTests
{
    /// <summary>Normal windows: each leaves room for the stable head twice over at factor 1.</summary>
    private static readonly int[] Windows = [32_000, 48_000, 64_000, 90_000, 200_000];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Property(MaxTest = 30, Replay = "(20261203,77)")]
    public async Task No_seed_however_extreme_makes_the_first_request_of_a_session_fail(PositiveInt count, NonNegativeInt pick, bool auto)
    {
        int exact = pick.Get % 3 == 0 ? int.MaxValue / 2 : count.Get;
        await using KernelBench bench = await KernelBench.CreateAsync(ModelScript.Say("Hello."));
        bench.Tokens = new Counting(exact);
        bench.Options = bench.Options with
        {
            CalibrateTokens = true,
            Provider = ProviderProfile.LocalDefault,
            Context = new CompilerOptions(Windows[pick.Get % Windows.Length]),
            MaxOutputTokens = 4_096,
            Working = auto ? WorkingSetting.Auto : null,
        };
        SessionActor session = await bench.StartSessionAsync();

        TurnResult result = await session.PromptAsync("Say hello.", Ct);

        Assert.True((result.Outcome, result.FinalText) == (TurnOutcome.EndTurn, "Hello."), $"a seed of {exact} tokens: {result.Outcome} {result.Error?.Value} {result.ErrorMessage}");
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<ContextCalibrationSeeded>());
    }

    [Theory]
    [InlineData(37, 4, "2")]
    [InlineData(255, 10, "2")]
    [InlineData(1, 100, "0.5")]
    [InlineData(256, 10, "9")]
    [InlineData(300, 100, "3")]
    public void A_seed_from_a_small_sample_keeps_to_the_bounds_of_contract_10(int exact, int estimated, string factor)
    {
        var record = new CalibrationRecord();
        record.Apply(new ContextCalibrationSeeded(new Domain.Ids.TurnId(1), exact, estimated));

        Assert.Equal(decimal.Parse(factor, System.Globalization.CultureInfo.InvariantCulture), record.Effective);
        Assert.False(record.Proven);
    }

    /// <summary>A counter that answers one count for every text.</summary>
    private sealed class Counting(int count) : ITokenCounter
    {
        public Task<int?> CountAsync(string text, ProviderProfile profile, CancellationToken cancellationToken) => Task.FromResult<int?>(count);
    }
}
