using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Working;
using Ag1.Kernel.Sessions;
using FsCheck;
using FsCheck.Xunit;

namespace Ag1.Kernel.Tests.Context.Working;

/// <summary>
/// The fixed modes, the setting's words, the rewrite scheduler's plan and the exact sharing out of the view (context pass 2B).
/// </summary>
public sealed class WorkingModeTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 3, 1, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(WorkingMode.Lean, 90_000, 32_768, 16_824)]
    [InlineData(WorkingMode.Balanced, 90_000, 32_768, 27_592)]
    [InlineData(WorkingMode.Roomy, 90_000, 32_768, 44_147)]
    [InlineData(WorkingMode.Lean, 200_000, 8_192, 32_000)]
    [InlineData(WorkingMode.Balanced, 200_000, 8_192, 64_000)]
    [InlineData(WorkingMode.Roomy, 1_000_000, 32_768, 160_000)]
    [InlineData(WorkingMode.Roomy, 32_000, 8_192, 21_760)]
    public void A_fixed_mode_is_a_share_of_the_usable_window_within_its_floor_and_cap(WorkingMode mode, int window, int output, int ceiling)
    {
        WorkingChoice choice = WorkingModes.Fixed(new WorkingSetting(mode), window, output, 2_048, head: 7_900);

        Assert.Equal(ceiling, choice.Ceiling);
        Assert.Equal((int)(ceiling * WorkingModes.LowWaterShare), choice.LowWater);
        Assert.True(choice.Ceiling >= (2 * 7_900) || choice.Ceiling == window - output - 2_048);
    }

    [Fact]
    public void A_ceiling_the_owner_gives_is_kept_within_the_room_the_window_leaves()
    {
        Assert.Equal((40_000, WorkingReason.Setting), Of(WorkingModes.Fixed(new WorkingSetting(WorkingMode.Fixed, 40_000), 90_000, 32_768, 2_048, 7_900)));
        Assert.Equal((55_184, WorkingReason.Room), Of(WorkingModes.Fixed(new WorkingSetting(WorkingMode.Fixed, 80_000), 90_000, 32_768, 2_048, 7_900)));
        Assert.Equal((16_824, WorkingReason.Setting), Of(WorkingModes.Fixed(new WorkingSetting(WorkingMode.Fixed, 5_000), 90_000, 32_768, 2_048, 7_900)));

        static (int, WorkingReason) Of(WorkingChoice choice) => (choice.Ceiling, choice.Reason);
    }

    [Theory]
    [InlineData("auto", null, true)]
    [InlineData("lean", null, true)]
    [InlineData("balanced", null, true)]
    [InlineData("roomy", null, true)]
    [InlineData("fixed", 48_000, true)]
    [InlineData("fixed", null, false)]
    [InlineData("fixed", 100, false)]
    [InlineData("lean", 48_000, false)]
    [InlineData("huge", null, false)]
    public void A_setting_is_one_of_the_five_words_and_only_fixed_takes_a_ceiling(string word, int? ceiling, bool valid)
    {
        WorkingSetting? setting = WorkingSetting.Parse(word, ceiling, out string? problem);

        Assert.Equal(valid, setting is not null);
        Assert.Equal(valid, problem is null);
        Assert.Equal(valid ? word : null, setting?.Word);
    }

    [Fact]
    public void The_scheduler_appends_within_a_turn_rewrites_at_a_prompt_and_for_free_on_a_cold_cache()
    {
        KernelOptions hosted = new(new byte[32]) { Provider = ProviderProfile.AnthropicDefault };
        KernelOptions local = new(new byte[32]) { Provider = ProviderProfile.LocalDefault };
        WorkingRecord record = Requested(Start);

        Assert.Equal(RewritePlan.AppendOnly, RewriteScheduler.Plan(2, Start.AddMinutes(4), record, hosted));
        Assert.Equal(RewritePlan.PromptBoundary, RewriteScheduler.Plan(1, Start.AddMinutes(4), record, hosted));
        Assert.Equal(new RewritePlan(RewritePermit.Cold, RewriteTrigger.ColdCache, 360), RewriteScheduler.Plan(2, Start.AddMinutes(6), record, hosted));

        // A server of the owner's keeps its prompt until another replaces it: never cold for a pause.
        Assert.Equal(RewritePlan.AppendOnly, RewriteScheduler.Plan(3, Start.AddHours(5), record, local));
        Assert.Equal(RewritePlan.PromptBoundary, RewriteScheduler.Plan(1, Start.AddHours(5), record, local));
    }

    [Fact]
    public void A_hosted_provider_that_never_reports_a_cached_token_makes_every_prompt_a_free_rewrite()
    {
        KernelOptions hosted = new(new byte[32]) { Provider = ProviderProfile.AnthropicDefault };
        WorkingRecord record = Requested(Start);
        for (int answer = 1; answer <= WorkingPolicy.CacheEvidence; answer++)
        {
            record.Apply(new TurnModelResponded(new TurnId(1), answer, Sha256Digest.Compute("r"u8), 1, 1_000, 10, StopReason.EndTurn), Start);
        }

        Assert.True(WorkingPolicy.RewritesFree(hosted, record));
        Assert.Equal(new RewritePlan(RewritePermit.Cold, RewriteTrigger.ColdCache), RewriteScheduler.Plan(1, Start.AddMinutes(1), record, hosted));
        Assert.Equal(RewritePlan.AppendOnly, RewriteScheduler.Plan(2, Start.AddMinutes(1), record, hosted));

        record.Apply(new TurnModelResponded(new TurnId(1), 9, Sha256Digest.Compute("r"u8), 1, 1_000, 10, StopReason.EndTurn, CachedInputTokens: 600), Start);
        Assert.False(WorkingPolicy.RewritesFree(hosted, record));
    }

    [Property(MaxTest = 500, Replay = "(20261203,5)")]
    public void Sharing_out_is_exact_and_in_proportion(NonNegativeInt total, NonNegativeInt[] weights)
    {
        long[] given = [.. weights.Take(7).Select(static weight => (long)weight.Get), 1];
        long[] parts = ViewBreakdown.Apportion(total.Get, given);

        Assert.Equal(total.Get, parts.Sum());
        Assert.All(parts, static part => Assert.True(part >= 0));
        decimal sum = given.Sum();
        Assert.All(Enumerable.Range(0, given.Length), at => Assert.True(Math.Abs(parts[at] - (total.Get * given[at] / sum)) < 1m));
    }

    private static WorkingRecord Requested(DateTimeOffset at)
    {
        var record = new WorkingRecord();
        record.Apply(new TurnModelRequested(new TurnId(1), 1, Sha256Digest.Compute("q"u8)), at);
        return record;
    }
}
