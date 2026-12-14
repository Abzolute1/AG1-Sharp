using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// An icon button that copies a text (v11 stage B, audit D15): the copy glyph at rest, a check mark for a second and a half once
/// copied, its accessible name following, then the copy glyph again. Never the word "Copy" under a message.
/// </summary>
internal sealed class CopyAction
{
    private const char CopyGlyph = (char)0xE8C8;
    private const char DoneGlyph = (char)0xE73E;
    private static readonly TimeSpan Shown = TimeSpan.FromMilliseconds(1_500);

    private readonly FontIcon _glyph;
    private readonly string _name;
    private readonly string _copied;
    private Func<string> _text = static () => string.Empty;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _timer;

    public CopyAction(string name, string copied)
    {
        _name = name;
        _copied = copied;
        _glyph = Ui.Glyph(CopyGlyph, 14, "Ag1MutedForegroundBrush");
        Button = new Button { Style = Ui.Style("Ag1SmallIconButton"), Content = _glyph };
        AutomationProperties.SetName(Button, name);
        ToolTipService.SetToolTip(Button, name);
        Button.Click += (_, _) => Copy();
    }

    /// <summary>The button.</summary>
    public Button Button { get; }

    /// <summary>Copies what <paramref name="text"/> gives when clicked; the button is <paramref name="id"/> to UI Automation.</summary>
    public void Bind(string id, Func<string> text)
    {
        AutomationProperties.SetAutomationId(Button, id);
        _text = text;
        Reset();
    }

    private void Copy()
    {
        if (!Faults.Copy(_text()))
        {
            return;
        }

        _glyph.Glyph = DoneGlyph.ToString();
        AutomationProperties.SetName(Button, _copied);
        _timer ??= Button.DispatcherQueue.CreateTimer();
        _timer.Interval = Shown;
        _timer.IsRepeating = false;
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
    }

    private void OnTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) => Reset();

    private void Reset()
    {
        _timer?.Stop();
        _glyph.Glyph = CopyGlyph.ToString();
        AutomationProperties.SetName(Button, _name);
    }
}
