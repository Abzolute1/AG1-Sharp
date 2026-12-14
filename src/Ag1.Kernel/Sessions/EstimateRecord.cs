using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Sessions;

/// <summary>
/// What a session's journal says about how good its token estimates were (audit 2026-12-02, V13): every answered request's estimate,
/// as <c>context.compiled</c> recorded it, against what the provider counted for it, as <c>turn.model_responded</c> recorded it. The
/// last plausible count is the anchor of the next estimate until a rebase or a changed configuration key makes the projection it was
/// counted for another one; a new calibration factor rescales what the anchored request was estimated at instead of dropping the anchor,
/// as a factor changes often while it settles. The recent pairs under the current key size the margin. Both are pure functions of the
/// journal, so a restarted session estimates as it did.
/// </summary>
internal sealed class EstimateRecord
{
    /// <summary>How many recent pairs the margin is sized from.</summary>
    public const int Window = 32;

    /// <summary>
    /// The least share of this build's estimate a provider's count may be and still be taken as a count of the same request: below it the
    /// count is one of part of the request, as some servers report only the tokens they did not have cached, and it is ignored.
    /// </summary>
    public const decimal Plausible = 0.4m;

    private readonly List<(long Estimate, long Actual)> _pairs = [];
    private (TurnId Turn, int Request, Sha256Digest Key, long Estimate, long Correction, decimal Factor)? _compiled;
    private (long Actual, long Raw, decimal Factor)? _anchor;
    private Sha256Digest? _key;

    /// <summary>
    /// What the provider counted for the last answered request under <see cref="AnchorKey"/>, less what this build estimated for it
    /// before any correction, under the factor it was compiled with: the correction of every later estimate while the projection only grows.
    /// Null when there is no anchor.
    /// </summary>
    public long? Anchor => _anchor is { } anchor ? anchor.Actual - anchor.Raw : null;

    /// <summary>The configuration key the anchor was counted under.</summary>
    public Sha256Digest? AnchorKey { get; private set; }

    /// <summary>The recent (estimate, count) pairs under the current key, oldest first.</summary>
    public IReadOnlyList<(long Estimate, long Actual)> Pairs => _pairs;

    /// <summary>
    /// The correction of a compile's estimate under <paramref name="key"/> (V13): the anchor's, while no rebase came after it, the anchored
    /// request was compiled under the same key, and the provider's counts are real (<paramref name="measured"/>; a scripted model's usage
    /// is made up). 0 otherwise, and 0 when there is no count to anchor to.
    /// </summary>
    /// <remarks>
    /// Under a calibration factor of <paramref name="factor"/> other than the anchored request's, its estimate is taken as it would have been
    /// under this one, scaled by their ratio, so that the correction is the count less the estimate of the same content under the same factor.
    /// </remarks>
    public long CorrectionFor(Sha256Digest key, bool measured, int? pendingRebase, decimal factor) =>
        measured && _anchor is { } anchor && AnchorKey == key && pendingRebase is null && anchor.Factor > 0
            ? anchor.Actual - (long)Math.Ceiling(anchor.Raw * factor / anchor.Factor)
            : 0;

    /// <summary>Applies one accepted event of the session's stream, under the calibration factor in force when it was compiled.</summary>
    public void Apply(EventPayload payload, decimal factor = 1m)
    {
        switch (payload)
        {
            case ContextCompiled { Compile: { } report } compiled:
                if (_key != report.Key)
                {
                    // Another key is another model, budget or wire: its estimates are another estimator's.
                    _pairs.Clear();
                    _key = report.Key;
                }

                _compiled = (compiled.TurnId, compiled.Request, report.Key, compiled.Stats.EstimatedTokens, report.Correction ?? 0, factor);
                break;
            case ContextRebased or CompactionActivated:
                // The projection the anchor was counted for changed.
                _anchor = null;
                AnchorKey = null;
                break;
            case TurnModelResponded responded when _compiled is { } request && request.Turn == responded.TurnId && request.Request == responded.Request:
                _compiled = null;
                Answered(request.Key, request.Estimate, request.Correction, request.Factor, responded.InputTokens);
                break;
            default:
                break;
        }
    }

    private void Answered(Sha256Digest key, long estimate, long correction, decimal factor, long actual)
    {
        long raw = estimate - correction;
        if (actual <= 0 || estimate <= 0 || raw <= 0 || actual < raw * Plausible)
        {
            return;
        }

        _anchor = (actual, raw, factor);
        AnchorKey = key;
        _pairs.Add((estimate, actual));
        if (_pairs.Count > Window)
        {
            _pairs.RemoveAt(0);
        }
    }
}
