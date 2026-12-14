using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Kernel.Context.Working;

namespace Ag1.Kernel.Tests.Context.Sweep;

/// <summary>
/// The offline sweep (context pass 2B): long generated sessions on the owner's kind of model at windows of 32K, 48K, 64K, 90K and 200K,
/// under Auto, Lean, Balanced, Roomy and a model's own budget, each measured for rewrites per 100 prompts, the share of each request the
/// provider's cache held, the tokens in view, the fetch-backs the scripted model needed and the summaries taken. The bounds are what the
/// design promises, with room: they catch a regression, not a tuning. Set <c>AG1S_SWEEP_OUT</c> to a file to have the table written there.
/// </summary>
public sealed class ContextSweepTests
{
    private const int Turns = 60;

    private static readonly int[] Windows = [32_000, 48_000, 64_000, 90_000, 200_000];

    private static readonly WorkingSetting?[] Modes = [WorkingSetting.Auto, new(WorkingMode.Lean), new(WorkingMode.Balanced), new(WorkingMode.Roomy), null];

    [Fact]
    public async Task Long_sessions_rewrite_rarely_keep_the_cache_stay_under_their_bounds_and_need_few_summaries()
    {
        var results = new List<SweepResult>();
        foreach (int window in Windows)
        {
            foreach (WorkingSetting? mode in Modes)
            {
                results.Add(await SweepRun.RunAsync(window, mode, Turns, seed: 20261203 + window));
            }
        }

        string table = SweepResult.Head + "\n" + string.Join('\n', results.Select(static result => result.Row));
        TestContext.Current.SendDiagnosticMessage(table);
        if (Environment.GetEnvironmentVariable("AG1S_SWEEP_OUT") is { Length: > 0 } file)
        {
            await File.WriteAllTextAsync(file, table + "\n", TestContext.Current.CancellationToken);
        }

        foreach (SweepResult result in results)
        {
            string where = string.Create(CultureInfo.InvariantCulture, $"{result.Window} {result.Mode}: {result.Row}");

            // Rewrite rarely: on a window of 64K or more not more than one prompt in three; on smaller ones, where the stable head alone
            // takes a third of the room, and in Lean, which trades rewrites for a small view on purpose, not more than two in three.
            bool tight = result.Window < 64_000 || string.Equals(result.Mode, WorkingSetting.LeanWord, StringComparison.Ordinal);
            Assert.True(result.RewritesPer100 <= (tight ? 65m : 35m), where);

            // Between rewrites the prefix only grows, so the provider's cache holds most of every request.
            Assert.True(result.CacheKept >= 0.85m, where);

            // The view stays within the room the window leaves the request.
            Assert.True(result.MaxView <= result.Window, where);
        }

        // With room to work in, the ladder suffices and nothing is summarised; Auto on the owner's 90K window keeps a working memory of
        // the earlier harness's order and well below the window.
        Assert.All(results.Where(static result => result.Window >= 64_000), static result => Assert.Equal(0, result.Summaries));
        SweepResult auto90 = results.Single(static result => result.Window == 90_000 && string.Equals(result.Mode, WorkingSetting.AutoWord, StringComparison.Ordinal));
        Assert.InRange(auto90.MeanView, 8_000, 60_000);

        // Leaner modes hold less in view than roomier ones.
        foreach (int window in Windows.Where(static window => window >= 90_000))
        {
            long lean = results.Single(result => result.Window == window && string.Equals(result.Mode, WorkingSetting.LeanWord, StringComparison.Ordinal)).MeanView;
            long roomy = results.Single(result => result.Window == window && string.Equals(result.Mode, WorkingSetting.RoomyWord, StringComparison.Ordinal)).MeanView;
            Assert.True(lean <= roomy, string.Create(CultureInfo.InvariantCulture, $"{window}: lean {lean}, roomy {roomy}"));
        }
    }
}
