using Ag1.Desktop.Presentation.Spinner;
using Ag1.Domain.Ports;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;

namespace Ag1.Desktop.Spinner;

/// <summary>
/// The window's one clock for its spinners (2026-12-03): one score, one random sequence, one pose a frame, given to every spinner that
/// may move, so that several on screen move in step. It listens to the frame only while a spinner may move and motion is allowed
/// (Windows' "Animation effects" and the owner's "Reduce motion", <see cref="Motion.Enabled"/>); otherwise it does not listen at all,
/// and every spinner shows the rest pose. A spinner that starts after a stop begins with a turn from rest. Used on the UI thread only.
/// </summary>
internal static class SpinnerClock
{
    /// <summary>How many frames pass between two looks up the tree for an ancestor that hides a spinner, about a quarter second.</summary>
    private const int LookEvery = 15;

    private static readonly List<TesseractSpinner> Spinners = [];
    private static readonly TesseractFigure Moving = new();
    private static readonly TesseractFigure Still = new();
    private static TesseractScore? _score;
    private static SolidColorBrush? _light;
    private static SolidColorBrush? _dark;
    private static bool _ticking;
    private static int _frames;

    /// <summary>Whether the clock listens to the frame now: a test can read it.</summary>
    public static bool Ticking => _ticking;

    /// <summary>A spinner was loaded.</summary>
    public static void Join(TesseractSpinner spinner)
    {
        Hook();
        if (!Spinners.Contains(spinner))
        {
            Spinners.Add(spinner);
        }

        Refresh();
    }

    /// <summary>A spinner was unloaded.</summary>
    public static void Leave(TesseractSpinner spinner)
    {
        _ = Spinners.Remove(spinner);
        Refresh();
    }

    /// <summary>
    /// Something changed that decides whether spinners move (one was shown or hidden, scrolled, its window minimised, motion turned off,
    /// the theme changed): starts or stops listening to the frame, and puts every spinner that does not move on the rest pose.
    /// </summary>
    public static void Refresh()
    {
        if (_light is null || _dark is null)
        {
            return;
        }

        bool motion = Motion.Enabled;
        bool any = false;
        foreach (TesseractSpinner spinner in Spinners)
        {
            if (motion && spinner.Active)
            {
                any = true;
            }
            else
            {
                spinner.Draw(Still, _dark.Color, _light.Color);
            }
        }

        if (any && !_ticking)
        {
            _score ??= new TesseractScore(new CryptoRandomSource(), TimeProvider.System);
            _score.Restart();
            CompositionTarget.Rendering += OnFrame;
            _ticking = true;
            Motion.Began();
        }
        else if (!any && _ticking)
        {
            CompositionTarget.Rendering -= OnFrame;
            _ticking = false;
        }

        if (_ticking)
        {
            Moving.Pose(_score!.Now());
            foreach (TesseractSpinner spinner in Spinners)
            {
                if (spinner.Active)
                {
                    spinner.Draw(Moving, _dark.Color, _light.Color);
                }
            }
        }
    }

    private static void OnFrame(object? sender, object args)
    {
        if (!Motion.Enabled || _score is null || _light is null || _dark is null)
        {
            Refresh();
            return;
        }

        bool look = ++_frames % LookEvery == 0;
        bool changed = false;
        Moving.Pose(_score.Now());
        Color dark = _dark.Color;
        Color light = _light.Color;
        for (int index = 0; index < Spinners.Count; index++)
        {
            TesseractSpinner spinner = Spinners[index];
            if (look && !spinner.Recheck())
            {
                changed = true;
                continue;
            }

            if (spinner.Active)
            {
                spinner.Draw(Moving, dark, light);
            }
        }

        if (changed)
        {
            Refresh();
        }
    }

    /// <summary>Once: the theme's two text brushes, and a redraw when the theme changes them, and when the appearance changes.</summary>
    private static void Hook()
    {
        if (_light is not null)
        {
            return;
        }

        _light = (SolidColorBrush)Application.Current.Resources["Ag1ForegroundBrush"];
        _dark = (SolidColorBrush)Application.Current.Resources["Ag1SubtleForegroundBrush"];
        _ = _light.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => Refresh());
        _ = _dark.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => Refresh());

        // A stopped clock has no next frame on which to notice Windows enabled motion again.
        Motion.Changed += static (_, _) => Refresh();

        // The interface size comes with the appearance.
        Theming.LiveAppearance.Changed += (_, _) =>
        {
            foreach (TesseractSpinner spinner in Spinners)
            {
                _ = spinner.Recheck();
            }

            Refresh();
        };
    }
}
