using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>
/// Design spec §7.12.2, AC-4.23: every default of the compile budget, at its boundaries. The values are
/// whole numbers derived by exact arithmetic, so each expectation here is exact.
/// </summary>
public sealed class BudgetTests
{
    [Theory]
    [InlineData(200_000, 124_000)]
    [InlineData(199_999, 48_000)]
    [InlineData(1_000_000, 160_000)]
    [InlineData(258_065, 160_000)]
    [InlineData(258_064, 159_999)]
    [InlineData(77_420, 48_000)]
    [InlineData(77_419, 47_999)]
    [InlineData(32_000, 19_840)]
    [InlineData(8_000, 4_960)]
    [InlineData(1, 0)]
    public void The_working_target_is_62_percent_of_the_window_under_the_cap_of_its_size_class(int window, int target) =>
        Assert.Equal(target, ContextBudget.From(new CompilerOptions(window)).Target);

    [Theory]
    [InlineData(0.62, 31_000)]
    [InlineData(0.35, 17_500)]
    [InlineData(0.34, 17_500)]
    [InlineData(0.0, 17_500)]
    [InlineData(0.47, 23_500)]
    [InlineData(0.80, 40_000)]
    [InlineData(0.99, 40_000)]
    public void The_target_ratio_is_used_within_35_and_80_percent(double ratio, int target) =>
        Assert.Equal(target, ContextBudget.From(new CompilerOptions(50_000, TargetRatio: (decimal)ratio)).Target);

    [Theory]
    [InlineData(null, 48_000)]
    [InlineData(20_000, 20_000)]
    [InlineData(8_192, 8_192)]
    [InlineData(8_191, 8_192)]
    [InlineData(1, 8_192)]
    [InlineData(100_000, 62_000)]
    public void A_cap_is_never_used_below_8192(int? cap, int target) =>
        Assert.Equal(target, ContextBudget.From(new CompilerOptions(100_000, Cap: cap)).Target);

    [Theory]
    [InlineData(0.78, 96_720)]
    [InlineData(0.55, 68_200)]
    [InlineData(0.10, 68_200)]
    [InlineData(0.90, 111_600)]
    [InlineData(1.00, 111_600)]
    public void The_low_water_mark_is_78_percent_of_the_target_within_55_and_90(double ratio, int lowWater) =>
        Assert.Equal(lowWater, ContextBudget.From(new CompilerOptions(200_000, LowWaterRatio: (decimal)ratio)).LowWater);

    [Theory]
    [InlineData(200_000, 12_400, 8_000, 5_600)]
    [InlineData(100_000, 4_800, 8_000, 5_600)]
    [InlineData(71_686, 4_444, 8_000, 5_600)]
    [InlineData(71_684, 4_444, 7_999, 5_599)]
    [InlineData(32_000, 1_984, 3_571, 2_499)]
    [InlineData(8_000, 496, 892, 624)]
    [InlineData(4_588, 284, 512, 358)]
    [InlineData(4_000, 248, 512, 358)]
    public void Leases_get_a_tenth_of_the_target_and_stubs_18_percent_between_512_and_8000_with_their_own_low_water(int window, int lease, int stubs, int stubLowWater)
    {
        ContextBudget budget = ContextBudget.From(new CompilerOptions(window));

        Assert.Equal((lease, stubs, stubLowWater), (budget.LeaseBudget, budget.StubBudget, budget.StubLowWater));
    }

    [Theory]
    [InlineData(0, 1.0, 0)]
    [InlineData(1, 1.0, 1)]
    [InlineData(3, 1.0, 1)]
    [InlineData(4, 1.0, 2)]
    [InlineData(3_000, 1.0, 1_000)]
    [InlineData(3_001, 1.0, 1_001)]
    [InlineData(3_000, 1.25, 1_250)]
    [InlineData(3_001, 1.25, 1_252)]
    [InlineData(4, 0.5, 1)]
    public void A_token_estimate_is_a_third_of_the_utf16_units_times_the_calibration_always_rounded_up(int units, double calibration, int tokens) =>
        Assert.Equal(tokens, ContextBudget.From(new CompilerOptions(100_000, Calibration: (decimal)calibration)).EstimateTokens(units));

    [Theory]
    [InlineData(16_000, 8_192, 7_308)]
    [InlineData(16_000, 4_096, 9_920)]
    [InlineData(40_000, 4_096, 24_800)]
    [InlineData(200_000, 8_192, 124_000)]
    [InlineData(200_000, 80_000, 117_952)]
    [InlineData(32_000, 32_768, 1)]
    public void The_target_leaves_the_window_room_for_the_answer_and_the_margin(int window, int output, int target)
    {
        // Audit 2026-12-02, V4: min(⌊window × ratio⌋, cap, window − output − margin), and never below 1.
        ContextBudget budget = ContextBudget.From(new CompilerOptions(window), output);

        Assert.Equal(target, budget.Target);
        Assert.Equal(target / 4, budget.ResultCap);
        Assert.True(window < output || budget.Target + output + ContextBudget.Margin(window) <= window);
    }

    [Theory]
    [InlineData(16_000, 500)]
    [InlineData(64_000, 2_000)]
    [InlineData(65_600, 2_048)]
    [InlineData(1_000_000, 2_048)]
    [InlineData(0, 0)]
    public void The_margin_is_a_thirty_second_of_the_window_at_most_2048_tokens(int window, int margin) =>
        Assert.Equal(margin, ContextBudget.Margin(window));

    [Fact]
    public void The_same_options_give_the_same_budget_and_nonsense_is_refused()
    {
        var options = new CompilerOptions(200_000);

        Assert.Equal(ContextBudget.From(options), ContextBudget.From(options with { }));
        Assert.Equal(new ContextBudget(124_000, 96_720, 12_400, 8_000, 5_600, 1m), ContextBudget.From(options));
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextBudget.From(new CompilerOptions(0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextBudget.From(new CompilerOptions(100_000, Calibration: 0m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextBudget.From(options).EstimateTokens(-1));
        Assert.Equal((100_000, 128L * 1024 * 1024), (ContextBudget.MaxMessages, ContextBudget.MaxBytes));
    }
}
