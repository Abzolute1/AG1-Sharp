using System.ComponentModel;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>
/// The live decode speed above the composer (the owner, 2026-12-05; row D-P8-114): one quiet figure, <c>43.2 tok/s</c>, at the right
/// of the composer's column just above its top edge, in the meta type with tabular numerals, no frame. It lies over the gap between the
/// transcript and the composer and takes no height, so nothing moves when it comes or goes; it fades in and out. It is the session on
/// screen's (<see cref="ConversationViewModel.Speed"/>), asked for its figure every <see cref="DecodeSpeed.Pace"/> while it follows a
/// server's counters, so the number changes about four times a second and never per token.
/// </summary>
internal sealed class DecodeSpeedView : Grid
{
    private readonly TextBlock _figure = Transcript.Ui.Text("Ag1TextMeta");
    private readonly Grid _column = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private DispatcherQueueTimer? _pace;
    private DecodeSpeed? _speed;

    public DecodeSpeedView()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Top;
        Padding = new Thickness(32, 0, 32, 0);

        // Over the composer's top padding, clear of its card and of the notes above it: it takes no room of the row.
        Height = 18;
        Margin = new Thickness(0, -10, 0, 0);
        _figure.HorizontalAlignment = HorizontalAlignment.Right;
        _figure.VerticalAlignment = VerticalAlignment.Center;
        _figure.TextAlignment = TextAlignment.Right;
        _figure.Margin = new Thickness(0, 0, 4, 0);
        _figure.Opacity = 0;
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_figure, FontNumeralAlignment.Tabular);
        AutomationProperties.SetAutomationId(_figure, "conversation.speed");
        AutomationProperties.SetAccessibilityView(_figure, AccessibilityView.Raw);
        _column.Children.Add(_figure);
        Children.Add(_column);
        Unloaded += (_, _) => _pace?.Stop();
        Loaded += (_, _) => Follow();
    }

    /// <summary>Follows the session on screen of <paramref name="context"/>, as wide as the composer's <paramref name="composerColumn"/>.</summary>
    internal void Attach(ShellContext context, FrameworkElement composerColumn)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(composerColumn);
        composerColumn.SizeChanged += (_, _) => _column.Width = composerColumn.ActualWidth;
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(ShellViewModel.Conversation) or null)
            {
                Watch(context.Shell.Conversation?.Speed);
            }
        };
        Watch(context.Shell.Conversation?.Speed);
    }

    private void Watch(DecodeSpeed? speed)
    {
        if (ReferenceEquals(speed, _speed))
        {
            return;
        }

        if (_speed is not null)
        {
            _speed.PropertyChanged -= Changed;
        }

        // Another chat: its figure or none, at once.
        _speed = speed;
        if (_speed is not null)
        {
            _speed.PropertyChanged += Changed;
        }

        Say(immediately: true);
        Follow();
    }

    private void Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(DecodeSpeed.Text))
        {
            Say(immediately: false);
        }
        else if (args.PropertyName is nameof(DecodeSpeed.IsActive))
        {
            Follow();
        }
    }

    /// <summary>Asks for the figure every <see cref="DecodeSpeed.Pace"/> while the session's speed follows a server's counters.</summary>
    private void Follow()
    {
        if (_speed is not { IsActive: true } || !IsLoaded)
        {
            _pace?.Stop();
            return;
        }

        if (_pace is null)
        {
            _pace = DispatcherQueue.CreateTimer();
            _pace.Interval = DecodeSpeed.Pace;
            _pace.IsRepeating = true;
            _pace.Tick += (_, _) => _speed?.Tick();
        }

        _pace.Start();
    }

    /// <summary>The figure: a new number in place; its coming and going faded with the app's own values.</summary>
    private void Say(bool immediately)
    {
        string text = _speed?.Text ?? string.Empty;
        bool shown = text.Length > 0;
        _figure.OpacityTransition = Motion.Enabled && !immediately ? new ScalarTransition { Duration = shown ? Motion.Normal : Motion.Collapse } : null;
        if (shown)
        {
            // A figure that goes keeps its last words while it fades.
            _figure.Text = text;
        }

        _figure.Opacity = shown ? 1 : 0;
        AutomationProperties.SetAccessibilityView(_figure, shown ? AccessibilityView.Content : AccessibilityView.Raw);
        AutomationProperties.SetName(_figure, !shown ? string.Empty : _speed is { IsLast: true } ? "Decode speed of the last request " + text : "Decode speed " + text);
    }
}
