using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Ag1.Desktop;

/// <summary>
/// The composer's <c>/</c> menu (skills of 2026-12-10), as Claude Code's: when the message is a <c>/</c> and the start of a name, a small
/// list just above the message box of the skills the owner may start, each its <c>/name</c> and what it does in one muted line, the first
/// marked. The keyboard never leaves the message box: Up and Down move the mark, Enter or Tab makes the message <c>/name </c>, Escape or
/// any text that is not a name closes it. A click on a row chooses it too. The list is read from the Host (<c>skill.list</c>) each time
/// the menu opens, so it shows what the Host gives now.
/// </summary>
internal sealed class SlashMenu
{
    private readonly TextBox _input;
    private readonly Func<ISettingsCalls?> _calls;
    private readonly StackPanel _rows = new() { Spacing = 0 };
    private readonly Border _sheet;
    private readonly Popup _popup;
    private IReadOnlyList<SkillSummaryBody> _skills = [];
    private IReadOnlyList<SkillSummaryBody> _shown = [];
    private int _marked;
    private bool _reading;

    private SlashMenu(TextBox input, UIElement card, Func<ISettingsCalls?> calls)
    {
        _input = input;
        _calls = calls;
        _sheet = new Border
        {
            Background = Brush("Ag1PopoverBrush"),
            BorderBrush = Brush("Ag1BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4),
            MinWidth = 320,
            MaxWidth = 560,
            Child = _rows,
        };
        AutomationProperties.SetAutomationId(_sheet, "composer.slash");
        AutomationProperties.SetName(_sheet, "Skills you can start");
        _popup = new Popup { Child = _sheet, IsLightDismissEnabled = false, ShouldConstrainToRootBounds = true };
        input.TextChanged += (_, _) => Follow();

        // The card's preview of a key comes before the message box's own, which sends on Enter: a key the menu takes never sends.
        card.PreviewKeyDown += OnKey;
        input.LosingFocus += (_, args) =>
        {
            // A click on a row moves the pointer, not the keyboard; anything else that takes the keyboard closes the menu.
            if (args.NewFocusedElement is not DependencyObject next || !Within(next))
            {
                Close();
            }
        };
    }

    /// <summary>Whether the menu shows now.</summary>
    public bool IsOpen => _popup.IsOpen;

    /// <summary>
    /// Gives <paramref name="input"/>, inside <paramref name="card"/>, the menu, reading the skills through <paramref name="calls"/>.
    /// </summary>
    public static SlashMenu Attach(TextBox input, UIElement card, Func<ISettingsCalls?> calls)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(calls);
        return new SlashMenu(input, card, calls);
    }

    private void Follow()
    {
        if (SlashChoices.Typed(_input.Text) is null)
        {
            Close();
            return;
        }

        if (!_popup.IsOpen && !_reading)
        {
            Faults.Run(ReadAsync);
            return;
        }

        Show();
    }

    private async Task ReadAsync()
    {
        if (_calls() is not { } calls)
        {
            return;
        }

        _reading = true;
        try
        {
            _skills = (await calls.CallAsync<EmptyBody, SkillListBody>(SkillMethods.List, new EmptyBody(), CancellationToken.None).ConfigureAwait(true)).Skills;
        }
        catch (HostCallException)
        {
            // A Host that cannot list skills shows no menu; the message is sent as typed either way.
            _skills = [];
        }
        finally
        {
            _reading = false;
        }

        _marked = 0;
        Show();
    }

    private void Show()
    {
        IReadOnlyList<SkillSummaryBody> shown = SlashChoices.Of(_skills, _input.Text);
        if (shown.Count == 0 || _input.XamlRoot is null)
        {
            Close();
            return;
        }

        if (!ReferenceEquals(shown, _shown) && !shown.Select(static skill => skill.Name).SequenceEqual(_shown.Select(static skill => skill.Name), StringComparer.Ordinal))
        {
            _marked = 0;
        }

        _shown = shown;
        _rows.Children.Clear();
        for (int at = 0; at < shown.Count; at++)
        {
            _rows.Children.Add(Row(shown[at], at == _marked));
        }

        _popup.XamlRoot = _input.XamlRoot;
        _sheet.Width = Math.Clamp(_input.ActualWidth, 320, 560);
        _sheet.Measure(new Windows.Foundation.Size(_sheet.Width, double.PositiveInfinity));
        Windows.Foundation.Point corner = _input.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
        _popup.HorizontalOffset = corner.X;
        _popup.VerticalOffset = Math.Max(0, corner.Y - _sheet.DesiredSize.Height - 8);
        _popup.IsOpen = true;
    }

    private Button Row(SkillSummaryBody skill, bool marked)
    {
        var words = new Grid { ColumnSpacing = 12 };
        words.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        words.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var name = new TextBlock { Text = "/" + skill.Name, Style = (Style)Application.Current.Resources["Ag1TextUi"], Foreground = Brush("Ag1ForegroundBrush") };
        var what = new TextBlock { Text = skill.Description, Style = (Style)Application.Current.Resources["Ag1TextUi"], Foreground = Brush("Ag1MutedForegroundBrush"), TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 };
        Grid.SetColumn(what, 1);
        words.Children.Add(name);
        words.Children.Add(what);

        // A button for the pointer and for UI Automation, never for the keyboard: the keyboard stays in the message box.
        var row = new Button
        {
            Style = (Style)Application.Current.Resources["Ag1ListRowButton"],
            Content = words,
            Padding = new Thickness(10, 6, 10, 6),
            CornerRadius = new CornerRadius(6),
            Background = marked ? Brush("Ag1HoverBrush") : Brush("Ag1TransparentBrush"),
            IsTabStop = false,
            AllowFocusOnInteraction = false,
        };
        AutomationProperties.SetAutomationId(row, "composer.slash." + skill.Name);
        AutomationProperties.SetName(row, "/" + skill.Name + ": " + skill.Description);
        row.Click += (_, _) => Choose(skill);
        return row;
    }

    private void OnKey(object sender, KeyRoutedEventArgs args)
    {
        if (!_popup.IsOpen || _shown.Count == 0 || !ReferenceEquals(args.OriginalSource, _input))
        {
            return;
        }

        switch (args.Key)
        {
            case VirtualKey.Down:
                _marked = (_marked + 1) % _shown.Count;
                Show();
                args.Handled = true;
                break;
            case VirtualKey.Up:
                _marked = (_marked + _shown.Count - 1) % _shown.Count;
                Show();
                args.Handled = true;
                break;
            case VirtualKey.Enter or VirtualKey.Tab:
                Choose(_shown[_marked]);
                args.Handled = true;
                break;
            case VirtualKey.Escape:
                Close();
                args.Handled = true;
                break;
        }
    }

    private void Choose(SkillSummaryBody skill)
    {
        Close();
        _input.Text = SlashChoices.Chosen(skill);
        _input.SelectionStart = _input.Text.Length;
        _ = _input.Focus(FocusState.Programmatic);
    }

    private void Close()
    {
        _popup.IsOpen = false;
        _shown = [];
    }

    private bool Within(DependencyObject element)
    {
        for (DependencyObject? at = element; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, _sheet))
            {
                return true;
            }
        }

        return false;
    }

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
