using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Ag1.Desktop;

/// <summary>
/// The motions of whole surfaces (C32, C43): a panel sliding in and out, the approval sheet rising and sinking, the effort slider's
/// knob, Settings' underline and its topics. Like <see cref="Motion"/>, which counts them, each lands at once when Windows' animation
/// effects are off.
/// </summary>
internal static class MotionMoves
{
    /// <summary>
    /// Slides <paramref name="element"/> in from <paramref name="fromX"/> device-independent pixels to its place, fading it in,
    /// over <paramref name="duration"/>; at once when motion is off.
    /// </summary>
    public static void SlideIn(UIElement element, float fromX, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(element);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Motion.Enabled)
        {
            element.Translation = Vector3.Zero;
            visual.Opacity = 1;
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Compositor compositor = visual.Compositor;
        CubicBezierEasingFunction decelerate = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));

        Vector3KeyFrameAnimation slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0f, new Vector3(fromX, 0, 0));
        slide.InsertKeyFrame(1f, Vector3.Zero, decelerate);
        slide.Duration = duration;
        slide.Target = "Translation";

        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, decelerate);
        fade.Duration = duration;

        visual.StartAnimation("Translation", slide);
        visual.StartAnimation(nameof(Visual.Opacity), fade);
        Motion.Began();
    }

    /// <summary>
    /// Slides <paramref name="element"/> out towards <paramref name="toX"/> device-independent pixels, fading it, over
    /// <see cref="Motion.PanelOut"/>, then runs <paramref name="done"/>; at once when motion is off.
    /// </summary>
    public static void SlideOut(UIElement element, float toX, Action done)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(done);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Motion.Enabled)
        {
            done();
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Compositor compositor = visual.Compositor;
        CubicBezierEasingFunction accelerate = compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(1f, 0.5f));
        CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        Vector3KeyFrameAnimation slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(1f, new Vector3(toX, 0, 0), accelerate);
        slide.Duration = Motion.PanelOut;
        slide.Target = "Translation";
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, 0f, accelerate);
        fade.Duration = Motion.PanelOut;
        visual.StartAnimation("Translation", slide);
        visual.StartAnimation(nameof(Visual.Opacity), fade);
        batch.End();
        batch.Completed += (_, _) =>
        {
            done();
            element.Translation = Vector3.Zero;
            visual.Opacity = 1;
        };
        Motion.Began();
    }

    /// <summary>
    /// Moves the effort slider's <paramref name="knob"/> and its <paramref name="shade"/> to <paramref name="x"/> and stretches its filled
    /// <paramref name="bar"/> to <paramref name="scaleX"/> (v11, stage D): over <see cref="Motion.Fast"/>, decelerating, when <paramref name="animate"/>
    /// and motion is on; at once otherwise.
    /// </summary>
    public static void Glide(UIElement knob, UIElement shade, float x, UIElement bar, float scaleX, bool animate)
    {
        ArgumentNullException.ThrowIfNull(knob);
        ArgumentNullException.ThrowIfNull(shade);
        ArgumentNullException.ThrowIfNull(bar);
        (Vector3 at, Vector3 scale) = (new Vector3(x, 0, 0), new Vector3(scaleX, 1, 1));
        if (!animate || !Motion.Enabled)
        {
            (knob.Translation, shade.Translation, bar.Scale) = (at, at, scale);
            return;
        }

        Compositor compositor = ElementCompositionPreview.GetElementVisual(knob).Compositor;
        foreach ((UIElement moved, string target, Vector3 to) in new[] { (knob, "Translation", at), (shade, "Translation", at), (bar, "Scale", scale) })
        {
            Vector3KeyFrameAnimation step = compositor.CreateVector3KeyFrameAnimation();
            step.InsertKeyFrame(1f, to, compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
            (step.Duration, step.Target) = (Motion.Fast, target);
            moved.StartAnimation(step);
        }

        Motion.Began();
    }

    /// <summary>The approval sheet rises <paramref name="fromY"/> pixels into place as its scrim fades in, over <see cref="Motion.SheetIn"/>; at once when motion is off.</summary>
    public static void Rise(UIElement sheet, UIElement scrim, float fromY) => Sheet(sheet, scrim, fromY, entering: true, done: null);

    /// <summary>The approval sheet sinks <paramref name="toY"/> pixels as it and its scrim fade, over <see cref="Motion.SheetOut"/>, then <paramref name="done"/> runs.</summary>
    public static void Sink(UIElement sheet, UIElement scrim, float toY, Action done) => Sheet(sheet, scrim, toY, entering: false, done);

    /// <summary>The sheet's entry, decelerating, or its exit, accelerating, never a bounce; with motion off it lands at once.</summary>
    private static void Sheet(UIElement sheet, UIElement scrim, float offset, bool entering, Action? done)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(scrim);
        Visual visual = ElementCompositionPreview.GetElementVisual(sheet);
        Visual dim = ElementCompositionPreview.GetElementVisual(scrim);
        if (!Motion.Enabled)
        {
            if (entering)
            {
                (sheet.Translation, visual.Opacity, dim.Opacity) = (Vector3.Zero, 1, 1);
            }

            done?.Invoke();
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(sheet, true);
        Compositor compositor = visual.Compositor;
        CubicBezierEasingFunction ease = entering
            ? compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f))
            : compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(1f, 0.5f));
        TimeSpan duration = entering ? Motion.SheetIn : Motion.SheetOut;
        CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        Vector3KeyFrameAnimation slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0f, new Vector3(0, entering ? offset : 0, 0));
        slide.InsertKeyFrame(1f, new Vector3(0, entering ? 0 : offset, 0), ease);
        (slide.Duration, slide.Target) = (duration, "Translation");
        visual.StartAnimation("Translation", slide);
        foreach (Visual faded in new[] { visual, dim })
        {
            ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, entering ? 0f : 1f);
            fade.InsertKeyFrame(1f, entering ? 1f : 0f, ease);
            fade.Duration = duration;
            faded.StartAnimation(nameof(Visual.Opacity), fade);
        }

        batch.End();
        batch.Completed += (_, _) =>
        {
            done?.Invoke();
            (visual.Opacity, dim.Opacity) = (1, 1);
        };
        Motion.Began();
    }

    /// <summary>The Settings tabs' underline sliding to the shown tab (the depth research, 2.7: 250 ms, decelerating).</summary>
    public static readonly TimeSpan Underline = TimeSpan.FromMilliseconds(250);

    /// <summary>A new topic of Settings rising into place (the depth research, 2.7: 167 ms, its fade 83 ms).</summary>
    public static readonly TimeSpan Topic = TimeSpan.FromMilliseconds(167);

    /// <summary>
    /// Moves a 1 px wide <paramref name="line"/> to <paramref name="x"/>, stretched to <paramref name="width"/>: over <see cref="Underline"/>
    /// with Windows' entrance curve (0, 0, 0, 1) when <paramref name="animate"/> and motion is on; at once otherwise.
    /// </summary>
    public static void Slide(UIElement line, float x, float width, bool animate)
    {
        ArgumentNullException.ThrowIfNull(line);
        (Vector3 at, Vector3 scale) = (new Vector3(x, 0, 0), new Vector3(Math.Max(width, 1), 1, 1));
        if (!animate || !Motion.Enabled)
        {
            (line.Translation, line.Scale) = (at, scale);
            return;
        }

        // The line's own visual may not be asked for once its Scale is set (WinUI refuses it): the thread's compositor is the same one.
        Compositor compositor = Microsoft.UI.Xaml.Media.CompositionTarget.GetCompositorForCurrentThread();
        CubicBezierEasingFunction entrance = compositor.CreateCubicBezierEasingFunction(new Vector2(0f, 0f), new Vector2(0f, 1f));
        foreach ((string target, Vector3 to) in new[] { ("Translation", at), ("Scale", scale) })
        {
            Vector3KeyFrameAnimation step = compositor.CreateVector3KeyFrameAnimation();
            step.InsertKeyFrame(1f, to, entrance);
            (step.Duration, step.Target) = (Underline, target);
            line.StartAnimation(step);
        }

        Motion.Began();
    }

    /// <summary>
    /// Shows a new topic of Settings: it rises 8 px into place over <see cref="Topic"/> with the entrance curve and fades in over
    /// <see cref="Motion.Fast"/>, linear; the old one was cut. At once when motion is off.
    /// </summary>
    public static void TopicIn(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Motion.Enabled)
        {
            (element.Translation, visual.Opacity) = (Vector3.Zero, 1);
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Compositor compositor = visual.Compositor;
        Vector3KeyFrameAnimation rise = compositor.CreateVector3KeyFrameAnimation();
        rise.InsertKeyFrame(0f, new Vector3(0, 8, 0));
        rise.InsertKeyFrame(1f, Vector3.Zero, compositor.CreateCubicBezierEasingFunction(new Vector2(0f, 0f), new Vector2(0f, 1f)));
        (rise.Duration, rise.Target) = (Topic, "Translation");
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, compositor.CreateLinearEasingFunction());
        fade.Duration = Motion.Fast;
        visual.StartAnimation("Translation", rise);
        visual.StartAnimation(nameof(Visual.Opacity), fade);
        Motion.Began();
    }

    /// <summary>
    /// The running line's new words cross-fading over the old in place (D-P8-65): the old fade out over <see cref="Motion.Collapse"/>
    /// and the new fade in over <see cref="Motion.Normal"/>, decelerating. At once when motion is off: the old are gone, the new shown.
    /// </summary>
    public static void CrossFade(UIElement going, UIElement coming)
    {
        ArgumentNullException.ThrowIfNull(going);
        ArgumentNullException.ThrowIfNull(coming);
        Visual old = ElementCompositionPreview.GetElementVisual(going);
        Visual fresh = ElementCompositionPreview.GetElementVisual(coming);
        if (!Motion.Enabled)
        {
            (old.Opacity, fresh.Opacity) = (0, 1);
            return;
        }

        Compositor compositor = fresh.Compositor;
        ScalarKeyFrameAnimation fadeOut = compositor.CreateScalarKeyFrameAnimation();
        fadeOut.InsertKeyFrame(0f, 1f);
        fadeOut.InsertKeyFrame(1f, 0f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(1f, 0.5f)));
        fadeOut.Duration = Motion.Collapse;
        ScalarKeyFrameAnimation fadeIn = compositor.CreateScalarKeyFrameAnimation();
        fadeIn.InsertKeyFrame(0f, 0f);
        fadeIn.InsertKeyFrame(1f, 1f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
        fadeIn.Duration = Motion.Normal;
        old.StartAnimation(nameof(Visual.Opacity), fadeOut);
        fresh.StartAnimation(nameof(Visual.Opacity), fadeIn);
        Motion.Began();
    }

    /// <summary>
    /// The running line's band of light (D-P8-65): <paramref name="travel"/>'s <c>Progress</c> goes from 0 to 1 over most of
    /// <paramref name="pass"/>, easing in and out, rests, and starts again, for as long as the band shows; <paramref name="gradient"/>'s
    /// offset follows it, read with the line's width and the band's from the same set, so a wider line never restarts the pass.
    /// Nothing starts when motion is off.
    /// </summary>
    public static void Sweep(CompositionPropertySet travel, CompositionGradientBrush gradient, TimeSpan pass)
    {
        ArgumentNullException.ThrowIfNull(travel);
        ArgumentNullException.ThrowIfNull(gradient);
        if (!Motion.Enabled)
        {
            return;
        }

        Compositor compositor = travel.Compositor;
        ExpressionAnimation offset = compositor.CreateExpressionAnimation("Vector2(travel.Progress * (travel.Width + travel.Band) - travel.Band, 0)");
        offset.SetReferenceParameter("travel", travel);
        gradient.StartAnimation(nameof(CompositionGradientBrush.Offset), offset);
        ScalarKeyFrameAnimation sweep = compositor.CreateScalarKeyFrameAnimation();
        sweep.InsertKeyFrame(0f, 0f);
        sweep.InsertKeyFrame(0.8f, 1f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0f), new Vector2(0.55f, 1f)));
        sweep.InsertKeyFrame(1f, 1f);
        sweep.Duration = pass;
        sweep.IterationBehavior = AnimationIterationBehavior.Forever;
        travel.StartAnimation("Progress", sweep);
        Motion.Began();
    }
}
