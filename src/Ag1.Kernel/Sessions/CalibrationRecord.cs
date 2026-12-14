using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// A session's token-estimate calibration, as its journal holds it (design spec P5.4 contract 10; plan revision 65,
/// design notes C1). The moving average follows every answered request; the factor in force
/// changes only where the journal says so, by its seed or by <c>context.calibrated</c>. Both are pure functions of the
/// journal, so a resumed session compiles under the factor it had.
/// </summary>
internal sealed class CalibrationRecord
{
    /// <summary>The weight of each new sample in the moving average.</summary>
    public const decimal Alpha = 0.2m;

    /// <summary>
    /// The bounds of the factor: [0.5, 9.0] (audit 2026-12-02, V13). Under contract 10's upper bound of 2.0 dense text was always counted
    /// short; a tokenizer that falls back to bytes writes up to three tokens for a UTF-16 unit, nine times the estimate's third.
    /// </summary>
    public const decimal MinFactor = 0.5m, MaxFactor = 9.0m;

    /// <summary>
    /// The bounds a seed keeps to when its sample is small: contract 10's [0.5, 2.0]. A seed is a prior, not evidence: the count of one short
    /// message includes a chat template's tokens and says little about the text that follows, so it may move the factor far only when it
    /// counts at least <see cref="SeedEvidence"/> tokens; beyond these bounds otherwise only real usage, the provider's counts, takes it.
    /// </summary>
    public const decimal SeedMin = 0.5m, SeedMax = 2.0m;

    /// <summary>The fewest exact tokens a seed must count to move the factor beyond <see cref="SeedMax"/>.</summary>
    public const int SeedEvidence = 256;

    /// <summary>Whether a provider's count stands behind the factor: at least one sample of real usage (otherwise it is a prior).</summary>
    public bool Proven => Samples > 0;

    /// <summary>The share of the factor in force the average may drift by before it is taken.</summary>
    public const decimal Drift = 0.10m;

    /// <summary>How many decimal places a factor that is taken keeps.</summary>
    public const int Places = 4;

    private (TurnId Turn, int Request, long Estimate, decimal Used)? _compiled;

    /// <summary>The moving average of the samples: 1, or the seed, until the first.</summary>
    public decimal Average { get; private set; } = 1m;

    /// <summary>The factor the session compiles under now.</summary>
    public decimal Effective { get; private set; } = 1m;

    /// <summary>How many samples the average has taken.</summary>
    public int Samples { get; private set; }

    /// <summary>Whether the session was seeded, or has compiled a request, so that a seed can no longer be taken.</summary>
    public bool Started { get; private set; }

    /// <summary>Whether the average has drifted from the factor in force by more than <see cref="Drift"/> of it.</summary>
    public bool Drifted => Math.Abs(Average - Effective) > Drift * Effective;

    /// <summary>The factor a compile takes when it changes the one in force: the average, rounded.</summary>
    public decimal Taken => Round(Average);

    /// <summary><paramref name="factor"/> clamped to the bounds and rounded as a factor that is taken.</summary>
    public static decimal Round(decimal factor) => Math.Round(Math.Clamp(factor, MinFactor, MaxFactor), Places, MidpointRounding.ToEven);

    /// <summary>Applies one accepted event of the session's stream.</summary>
    public void Apply(EventPayload payload)
    {
        switch (payload)
        {
            case ContextCalibrationSeeded seeded when !Started && seeded.ExactTokens > 0 && seeded.EstimatedTokens > 0:
                decimal ratio = (decimal)seeded.ExactTokens / seeded.EstimatedTokens;
                Average = Effective = Round(seeded.ExactTokens < SeedEvidence ? Math.Clamp(ratio, SeedMin, SeedMax) : ratio);
                Started = true;
                break;
            case ContextCalibrated calibrated:
                Effective = calibrated.FactorTenThousandths / 10_000m;
                break;
            case ContextCompiled compiled:
                Started = true;
                // A sample is of the estimate before any correction by an anchor (V13): it is what the factor multiplied.
                _compiled = (compiled.TurnId, compiled.Request, compiled.Stats.EstimatedTokens - (compiled.Compile?.Correction ?? 0), Effective);
                break;
            case TurnModelResponded responded when _compiled is { } request && request.Turn == responded.TurnId && request.Request == responded.Request:
                _compiled = null;
                Sample(responded.InputTokens, request.Estimate, request.Used);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// One answered request: what the provider counted against the estimate it was compiled with, which the factor it
    /// was compiled under had multiplied. A request with no count, or no estimate, gives no sample.
    /// </summary>
    private void Sample(int actual, long estimate, decimal used)
    {
        if (actual <= 0 || estimate <= 0)
        {
            return;
        }

        decimal sample = actual * used / estimate;
        Average = Math.Clamp(Average + (Alpha * (sample - Average)), MinFactor, MaxFactor);
        Samples++;
    }
}
