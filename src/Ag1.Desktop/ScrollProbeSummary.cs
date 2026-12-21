#if DEBUG
using System.Globalization;

namespace Ag1.Desktop;

/// <summary>What the run found, in one line.</summary>
internal sealed class ScrollProbeSummary
{
    private double _lastOffset = double.NaN;
    private int _lastTop = -1;
    private double _lastTopInView;

    public long LastTicks { get; set; }

    public int Frames { get; private set; }

    public bool Reached { get; set; }

    public string? EndState { get; set; }

    private int Decreases { get; set; }

    private double WorstDecrease { get; set; }

    private int BackMoves { get; set; }

    private double WorstBackMove { get; set; }

    private int Shifted { get; set; }

    private double WorstShift { get; set; }

    private int Slow { get; set; }

    private double WorstFrame { get; set; }

    private double Drift { get; set; }

    private double EndGap { get; set; }

    private bool Following { get; set; }

    private int StepErrors { get; set; }

    private double WorstStepError { get; set; }

    /// <summary>Keep the first mismatch next to the totals so a bad frame can be found in the trace.</summary>
    public string? FirstMismatch { get; set; }

    /// <summary>A step of <paramref name="step"/> pixels, of which <paramref name="room"/> were left before the end, moved what the reader saw <paramref name="moved"/>.</summary>
    public bool Step(double step, double room, double moved)
    {
        double error = moved > step + 1 ? moved - step : moved < room - 1 ? room - moved : 0;
        if (error > 0)
        {
            StepErrors++;
            WorstStepError = Math.Max(WorstStepError, error);
            return false;
        }

        return true;
    }

    /// <summary>A held frame: how far the view stood from the end, and whether it followed.</summary>
    public void Held(double gap, bool following)
    {
        EndGap = Math.Max(EndGap, gap);
        Following = following;
    }

    public void Add(int index, double ms, double offset, double asked, double shift, int top, double topInView)
    {
        Frames++;
        if (index >= 0)
        {
            if (!double.IsNaN(_lastOffset) && offset < _lastOffset - 0.5)
            {
                Decreases++;
                WorstDecrease = Math.Max(WorstDecrease, _lastOffset - offset);
            }

            if (top >= 0 && top == _lastTop)
            {
                Drift = Math.Max(Drift, Math.Abs(topInView - _lastTopInView));
            }

            // The block at the view's top moved down on screen while the reader only ever asked to go down: the view went back.
            if (top >= 0 && top == _lastTop && topInView > _lastTopInView + 0.5)
            {
                BackMoves++;
                WorstBackMove = Math.Max(WorstBackMove, topInView - _lastTopInView);
            }

            if (shift > 0.5)
            {
                Shifted++;
                WorstShift = Math.Max(WorstShift, shift);
            }

            if (Frames > 1 && ms > 6.5)
            {
                Slow++;
                WorstFrame = Math.Max(WorstFrame, ms);
            }
        }

        _ = asked;
        _lastOffset = offset;
        (_lastTop, _lastTopInView) = (top, topInView);
    }

    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"reached={Reached} drift={Drift:F1} endGap={EndGap:F1} following={Following} frames={Frames} stepErrors={StepErrors} worstStepError={WorstStepError:F1} decreases={Decreases} worstDecrease={WorstDecrease:F1} backMoves={BackMoves} worstBackMove={WorstBackMove:F1} shifted={Shifted} worstShift={WorstShift:F1} slowFrames={Slow} worstFrameMs={WorstFrame:F1}{FirstMismatch}{EndState}");
}
#endif
