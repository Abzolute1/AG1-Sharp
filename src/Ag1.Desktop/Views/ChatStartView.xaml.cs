using System.ComponentModel;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Ag1.Desktop.Views;

/// <summary>
/// The start (<see cref="ChatStart"/>): its line, its box and the three points, shown as the start says; Enter sends, Shift+Enter starts
/// a new line. When it shows and what a send does are <see cref="ChatStartPresenter"/>'s and the start's.
/// </summary>
internal sealed partial class ChatStartView : UserControl
{
    private ChatStart? _start;
    private Action? _send;

    public ChatStartView()
    {
        InitializeComponent();
        Visibility = Visibility.Collapsed;
        foreach (string point in ChatStart.Points)
        {
            PointList.Children.Add(new TextBlock { Text = point, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Style = (Style)Application.Current.Resources["Ag1TextCaption"] });
        }

        Box.TextChanged += (_, _) =>
        {
            if (_start is not null)
            {
                _start.Text = Box.Text;
            }

            Settle();
        };
        Box.PreviewKeyDown += OnKey;
        SendButton.Click += (_, _) => _send?.Invoke();
    }

    /// <summary>Shows <paramref name="start"/>; <paramref name="send"/> sends what its box holds.</summary>
    internal void Attach(ChatStart start, Action send)
    {
        ArgumentNullException.ThrowIfNull(start);
        (_start, _send) = (start, send);
        start.PropertyChanged += OnChanged;
        Settle();
    }

    /// <summary>Puts the keyboard in the box.</summary>
    internal void FocusBox() => Box.Focus(FocusState.Programmatic);

    private void OnChanged(object? sender, PropertyChangedEventArgs args) => Settle();

    private void Settle()
    {
        if (_start is not { } start)
        {
            return;
        }

        GreetingLine.Text = start.Line;
        if (!string.Equals(Box.Text, start.Text, StringComparison.Ordinal))
        {
            Box.Text = start.Text;
        }

        ModelName.Text = start.Model;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ModelName, start.Model.Length == 0 ? "The default model" : "Model: " + start.Model);
        PlaceLine.Text = start.Place ?? string.Empty;
        PlaceLine.Visibility = start.Place is null ? Visibility.Collapsed : Visibility.Visible;
        Problem.Text = start.Notice ?? string.Empty;
        Problem.Visibility = start.Notice is null ? Visibility.Collapsed : Visibility.Visible;
        PointList.Visibility = start.ShowsPoints ? Visibility.Visible : Visibility.Collapsed;
        SendButton.IsEnabled = !start.IsSending && start.Text.Trim().Length > 0;
    }

    private void OnKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter)
        {
            return;
        }

        bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        if (!shift)
        {
            args.Handled = true;
            _send?.Invoke();
        }
    }
}
