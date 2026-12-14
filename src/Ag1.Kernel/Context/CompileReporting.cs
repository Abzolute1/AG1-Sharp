using Ag1.Contracts.Events;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Context;

/// <summary>What <c>context.compiled</c> says of its compile (design spec §7.12.7).</summary>
internal static class CompileReporting
{
    /// <summary>
    /// What the compile reports of itself under <paramref name="key"/>. A changed key is a rebase with nothing unchanged; a rebase
    /// that was journaled before the compile, a compaction's, makes it a rebase too, with nothing unchanged from that rebase's first
    /// changed index on (audit 2026-12-02, V2).
    /// </summary>
    public static CompileReport Report(CompileStats stats, Sha256Digest key, bool rekeyed, int? journaled) => new(
        key,
        stats.TokensBefore,
        stats.TokensAfter,
        stats.Target,
        stats.LowWater,
        stats.FixedTokens,
        stats.ProtectedMessages,
        stats.LeasedTokens,
        stats.ResidentStubTokens,
        stats.Headroom,
        stats.OverTargetTokens,
        rekeyed ? 0 : Math.Min(stats.UnchangedPrefix, journaled ?? int.MaxValue),
        stats.Rebase || rekeyed || journaled is not null,
        Counts(stats.AtRung),
        stats.Correction == 0 ? null : stats.Correction);

    /// <summary>The report with the working memory the compile was under, what the request holds by kind, and the reads back since the prompt (context pass 2B).</summary>
    public static CompileReport Report(CompileStats stats, Sha256Digest key, bool rekeyed, int? journaled, Working.WorkingChoice working, ViewReport view) =>
        Report(stats, key, rekeyed, journaled) with
        {
            Working = working.Report,
            View = view,
            FetchedBack = stats.FetchedBack > 0 ? stats.FetchedBack : null,
        };

    private static RungCounts Counts(IReadOnlyDictionary<Rung, int> at) => new(
        at.GetValueOrDefault(Rung.ResultStub),
        at.GetValueOrDefault(Rung.PayloadStub),
        at.GetValueOrDefault(Rung.ThinkingDropped),
        at.GetValueOrDefault(Rung.MetadataEvicted),
        at.GetValueOrDefault(Rung.RoundPruned),
        at.GetValueOrDefault(Rung.SegmentArchived),
        at.GetValueOrDefault(Rung.Summarised));
}
