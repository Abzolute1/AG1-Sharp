using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Ag1.Installer.Views;

/// <summary>
/// A folder's path in at most two lines: when the whole path does not fit, folders from its middle give way to an ellipsis, the drive and
/// the last two parts always shown (<c>C:\Users\…\Programs\AG1Sharp</c>). The whole path is its tooltip and its accessible name. It is
/// measured with a second text block of the same style at the width it is given, so the cut is made where the text would wrap.
/// </summary>
internal sealed class PathText : Grid
{
    private const int Lines = 2;

    private readonly TextBlock _shown = new() { TextWrapping = TextWrapping.Wrap, MaxLines = Lines, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _measure = new() { TextWrapping = TextWrapping.Wrap };
    private string _path = string.Empty;
    private double _fitted = -1;

    public PathText()
    {
        Children.Add(_shown);
        SizeChanged += (_, args) =>
        {
            if (Math.Abs(args.NewSize.Width - _fitted) > 0.5)
            {
                Fit(args.NewSize.Width);
            }
        };
    }

    /// <summary>The style of the text, as a <see cref="TextBlock"/>'s.</summary>
    public Style? TextStyle
    {
        get => _shown.Style;
        set
        {
            _shown.Style = value;
            _measure.Style = value;
            _shown.TextWrapping = TextWrapping.Wrap;
            _measure.TextWrapping = TextWrapping.Wrap;
            Fit(ActualWidth);
        }
    }

    /// <summary>The automation id of the text, for the tests.</summary>
    public string TextId
    {
        get => AutomationProperties.GetAutomationId(_shown);
        set => AutomationProperties.SetAutomationId(_shown, value);
    }

    /// <summary>The whole path.</summary>
    public string Path
    {
        get => _path;
        set
        {
            _path = value;
            ToolTipService.SetToolTip(this, value);
            AutomationProperties.SetName(_shown, value);
            Fit(ActualWidth);
        }
    }

    /// <summary>The text block shown, for its colour.</summary>
    public TextBlock Text => _shown;

    private void Fit(double width)
    {
        if (width <= 0 || string.IsNullOrEmpty(_path))
        {
            _shown.Text = _path;
            return;
        }

        _fitted = width;
        double limit = TextHeight("A\nA", width) + 0.5;
        foreach (string candidate in Elisions(_path))
        {
            if (TextHeight(candidate, width) <= limit)
            {
                _shown.Text = candidate;
                return;
            }
        }

        // Not even the drive and the last two parts fit in two lines: the shortest form, cut at its end with an ellipsis.
        _shown.Text = Elisions(_path).Last();
    }

    private double TextHeight(string text, double width)
    {
        _measure.Text = text;
        _measure.Measure(new Size(width, double.PositiveInfinity));
        return _measure.DesiredSize.Height;
    }

    /// <summary>The path, then shorter forms of it, each with one more folder of its middle given to the ellipsis, from the middle outwards.</summary>
    internal static IEnumerable<string> Elisions(string path)
    {
        yield return path;
        string[] parts = path.Split('\\');
        if (parts.Length <= 4)
        {
            yield break;
        }

        // Kept: parts[..head] and parts[tail..]; the drive (parts[0]) and the last two always stay.
        int head = parts.Length / 2;
        int tail = head;
        bool fromHead = true;
        while (head > 1 || tail < parts.Length - 2)
        {
            if ((fromHead && head > 1) || tail >= parts.Length - 2)
            {
                head--;
            }
            else
            {
                tail++;
            }

            fromHead = !fromHead;
            yield return string.Join('\\', [.. parts[..head], "…", .. parts[tail..]]);
        }
    }
}
