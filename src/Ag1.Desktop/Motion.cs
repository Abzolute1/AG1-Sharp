using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;

namespace Ag1.Desktop;

/// <summary>
/// The desktop's motion (plan revision 87, design notes C32): fixed durations from Fluent 2, entries that
/// decelerate, exits shorter than entries, and every animation run on the composition thread so that it never waits for
/// layout. When Windows' "Animation effects" setting is off, nothing moves: each change lands at once. Keyboard actions are
/// never animated; the caller decides that. It is the only place the app starts an animation (C43), and it counts them: a test
/// can stand in for the Windows setting and read the count in a debug build. The one moving thing drawn frame by
/// frame, the tesseract spinner, asks <see cref="Enabled"/> here before it moves and is counted here when its clock starts.
/// </summary>
internal static class Motion
{
#if DEBUG
    /// <summary>
    /// The test-only switch, <c>off</c> or <c>on</c>, standing in for Windows' setting (C43): a test must not change the owner's own.
    /// </summary>
    public const string SwitchVariable = "AG1S_DESKTOP_MOTION";
#endif

    /// <summary>Feedback such as a hover or a press (v11: about 80 ms).</summary>
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(83);

    /// <summary>A hover easing out, a chevron turning, a menu rising (the depth research, 2.7: 167 ms).</summary>
    public static readonly TimeSpan Out = TimeSpan.FromMilliseconds(167);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Microsoft.UI.Xaml.VisualStateGroup, Microsoft.UI.Xaml.Controls.Panel> Followed = [];

    /// <summary>A small element appearing, such as a button.</summary>
    public static readonly TimeSpan Normal = TimeSpan.FromMilliseconds(150);

    /// <summary>A block opening (v11: 150 ms, decelerating).</summary>
    public static readonly TimeSpan Expand = TimeSpan.FromMilliseconds(150);

    /// <summary>A block closing (v11: 100 ms).</summary>
    public static readonly TimeSpan Collapse = TimeSpan.FromMilliseconds(100);

    /// <summary>A panel entering (v11: 200 ms).</summary>
    public static readonly TimeSpan Panel = TimeSpan.FromMilliseconds(200);

    /// <summary>A panel leaving (v11: 150 ms).</summary>
    public static readonly TimeSpan PanelOut = TimeSpan.FromMilliseconds(150);

    /// <summary>A new block of the transcript arriving (v11 stage B: 120 ms); streaming text never moves.</summary>
    public static readonly TimeSpan Block = TimeSpan.FromMilliseconds(120);

    /// <summary>The command palette appearing (v11, stage C: 120 ms, decelerating).</summary>
    public static readonly TimeSpan PaletteIn = TimeSpan.FromMilliseconds(120);

    /// <summary>The command palette leaving (v11, stage C: 80 ms).</summary>
    public static readonly TimeSpan PaletteOut = TimeSpan.FromMilliseconds(80);

    /// <summary>The approval sheet rising into place (v11, stage D: 160 ms, decelerating).</summary>
    public static readonly TimeSpan SheetIn = TimeSpan.FromMilliseconds(160);

    /// <summary>The approval sheet leaving (v11, stage D: 100 ms).</summary>
    public static readonly TimeSpan SheetOut = TimeSpan.FromMilliseconds(100);

    private static readonly UISettings Settings = new();
#if DEBUG
    private static readonly string? Switch = Environment.GetEnvironmentVariable(SwitchVariable);
    private static int _started;

    /// <summary>An animation was started (C43), on the UI thread.</summary>
    public static event EventHandler? Started;

    /// <summary>Whether a test set the switch, and so reads the count.</summary>
    public static bool Counted => Switch is "off" or "on";

    /// <summary>How many animations this process has started.</summary>
    public static int Count => Volatile.Read(ref _started);
#endif

    /// <summary>Whether the owner asked for less motion in Settings → Appearance.</summary>
    public static bool Reduced
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                NotifyChanged();
            }
        }
    }

    /// <summary>Notifies long-running animations on the UI thread when either preference changes.</summary>
    public static event EventHandler? Changed;

    /// <summary>Re-evaluate the current preference, including Windows' animation setting.</summary>
    public static void NotifyChanged() => Changed?.Invoke(null, EventArgs.Empty);

    /// <summary>Both Windows and the app must allow animations. Only the debug build substitutes a Windows preference in tests.</summary>
    public static bool Enabled => !Reduced && SystemMotion;

#if DEBUG
    private static bool SystemMotion => Switch switch
    {
        "off" => false,
        "on" => true,
        _ => Settings.AnimationsEnabled,
    };
#else
    private static bool SystemMotion => Settings.AnimationsEnabled;
#endif

    /// <summary>Fades <paramref name="element"/> in over the normal duration; at once when motion is off.</summary>
    public static void FadeIn(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Enabled)
        {
            visual.Opacity = 1;
            return;
        }

        Compositor compositor = visual.Compositor;
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
        fade.Duration = Normal;
        visual.StartAnimation(nameof(Visual.Opacity), fade);
        Began();
    }

    /// <summary>Fades a new block of the transcript in over <see cref="Block"/>; at once when motion is off.</summary>
    public static void Enter(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Enabled)
        {
            visual.Opacity = 1;
            return;
        }

        Compositor compositor = visual.Compositor;
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f)));
        fade.Duration = Block;
        visual.StartAnimation(nameof(Visual.Opacity), fade);
        Began();
    }

    /// <summary>Fades <paramref name="element"/> in once it is shown, over the normal duration; nothing when motion is off.</summary>
    public static void FadeInWhenShown(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (Enabled)
        {
            element.Loaded += (_, _) => FadeIn(element);
        }
    }

    /// <summary>
    /// Makes <paramref name="panel"/>'s background fade between the brushes it is given over <see cref="Fast"/>, as a hover or a
    /// press does (v11); when motion is off it changes at once.
    /// </summary>
    public static void FadeBackground(Microsoft.UI.Xaml.Controls.Panel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        panel.BackgroundTransition = Enabled ? new BrushTransition { Duration = Fast } : null;
        if (Enabled)
        {
            panel.Loaded += (_, _) => FollowStates(panel);
        }
    }

    /// <summary>
    /// Times <paramref name="panel"/>'s fades by the state its control enters (the depth research, 2.7): a hover eases in over
    /// <see cref="Fast"/> and out over <see cref="Out"/>, a press lands at once and eases out over <see cref="Fast"/>.
    /// </summary>
    private static void FollowStates(Microsoft.UI.Xaml.Controls.Panel panel)
    {
        for (DependencyObject? at = panel; at is FrameworkElement element; at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at))
        {
            if (Microsoft.UI.Xaml.VisualStateManager.GetVisualStateGroups(element).FirstOrDefault(static group => string.Equals(group.Name, "CommonStates", StringComparison.Ordinal)) is { } states)
            {
                if (Followed.TryAdd(states, panel))
                {
                    states.CurrentStateChanging += (_, change) => panel.BackgroundTransition = Timing(change.OldState?.Name, change.NewState?.Name);
                }

                return;
            }

            if (at is Microsoft.UI.Xaml.Controls.Control)
            {
                return;
            }
        }
    }

    /// <summary>The fade from <paramref name="from"/> to <paramref name="to"/>: null where the change lands at once.</summary>
    internal static BrushTransition? Timing(string? from, string? to) =>
        to is null || to.StartsWith("Pressed", StringComparison.Ordinal) || to is "Disabled" or "Selected" ? null
        : from is not null && from.StartsWith("Pressed", StringComparison.Ordinal) ? new BrushTransition { Duration = Fast }
        : to.StartsWith("PointerOver", StringComparison.Ordinal) ? new BrushTransition { Duration = Fast }
        : new BrushTransition { Duration = Out };

    /// <summary>
    /// Turns <paramref name="element"/> to <paramref name="degrees"/> about the point <paramref name="centre"/> (a chevron opening): over
    /// <see cref="Out"/> with Windows' point-to-point curve; at once when motion is off.
    /// </summary>
    public static void Rotate(FrameworkElement element, float degrees, Vector2 centre)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.CenterPoint = new Vector3(centre, 0);
        if (!Enabled || !element.IsLoaded)
        {
            element.Rotation = degrees;
            return;
        }

        Compositor compositor = Microsoft.UI.Xaml.Media.CompositionTarget.GetCompositorForCurrentThread();
        ScalarKeyFrameAnimation turn = compositor.CreateScalarKeyFrameAnimation();
        turn.InsertKeyFrame(1f, degrees, compositor.CreateCubicBezierEasingFunction(new Vector2(0.55f, 0.55f), new Vector2(0f, 1f)));
        (turn.Duration, turn.Target) = (Out, nameof(UIElement.Rotation));
        element.StartAnimation(turn);
        Began();
    }

    /// <summary>
    /// A menu opening (the depth research, 2.7): it rises <paramref name="fromY"/> px into place over <see cref="Out"/> with the entrance
    /// curve and fades in over <see cref="Fast"/>, linear; at once when motion is off.
    /// </summary>
    public static void MenuIn(UIElement element, float fromY)
    {
        ArgumentNullException.ThrowIfNull(element);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Enabled)
        {
            (element.Translation, visual.Opacity) = (Vector3.Zero, 1);
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Compositor compositor = visual.Compositor;
        Vector3KeyFrameAnimation rise = compositor.CreateVector3KeyFrameAnimation();
        rise.InsertKeyFrame(0f, new Vector3(0, fromY, 0));
        rise.InsertKeyFrame(1f, Vector3.Zero, compositor.CreateCubicBezierEasingFunction(new Vector2(0f, 0f), new Vector2(0f, 1f)));
        (rise.Duration, rise.Target) = (Out, "Translation");
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, compositor.CreateLinearEasingFunction());
        fade.Duration = Fast;
        visual.StartAnimation("Translation", rise);
        visual.StartAnimation(nameof(Visual.Opacity), fade);
        Began();
    }

    /// <summary>A menu closing: it fades out over <see cref="Fast"/>, linear, then <paramref name="done"/> runs; at once when motion is off.</summary>
    public static void MenuOut(UIElement element, Action done)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(done);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Enabled)
        {
            done();
            return;
        }

        Compositor compositor = visual.Compositor;
        CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, 0f, compositor.CreateLinearEasingFunction());
        fade.Duration = Fast;
        visual.StartAnimation(nameof(Visual.Opacity), fade);
        batch.End();
        batch.Completed += (_, _) =>
        {
            done();
            visual.Opacity = 1;
        };
        Began();
    }

    /// <summary>
    /// Shows <paramref name="element"/> dropping into place from <paramref name="fromY"/> device-independent pixels above, fading in,
    /// over <see cref="PaletteIn"/>, decelerating and without a bounce; at once when motion is off.
    /// </summary>
    public static void Drop(UIElement element, float fromY)
    {
        ArgumentNullException.ThrowIfNull(element);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Enabled)
        {
            element.Translation = Vector3.Zero;
            visual.Opacity = 1;
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Compositor compositor = visual.Compositor;
        CubicBezierEasingFunction decelerate = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
        Vector3KeyFrameAnimation slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0f, new Vector3(0, fromY, 0));
        slide.InsertKeyFrame(1f, Vector3.Zero, decelerate);
        slide.Duration = PaletteIn;
        slide.Target = "Translation";
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, decelerate);
        fade.Duration = PaletteIn;
        visual.StartAnimation("Translation", slide);
        visual.StartAnimation(nameof(Visual.Opacity), fade);
        Began();
    }

    /// <summary>Fades <paramref name="element"/> out over <see cref="PaletteOut"/>, then runs <paramref name="done"/>; at once when motion is off.</summary>
    public static void FadeOut(UIElement element, Action done)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(done);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Enabled)
        {
            done();
            return;
        }

        Compositor compositor = visual.Compositor;
        CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, 0f, compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(1f, 0.5f)));
        fade.Duration = PaletteOut;
        visual.StartAnimation(nameof(Visual.Opacity), fade);
        batch.End();
        batch.Completed += (_, _) =>
        {
            done();
            visual.Opacity = 1;
        };
        Began();
    }

    /// <summary>Counts an animation that was started (C43).</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    internal static void Began()
    {
#if DEBUG
        _ = Interlocked.Increment(ref _started);
        Started?.Invoke(null, EventArgs.Empty);
#endif
    }
}
