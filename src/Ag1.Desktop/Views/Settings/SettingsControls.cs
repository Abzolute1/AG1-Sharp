using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Settings' small quiet controls, as the v13 boards draw them: the bordered dropdown (26 px) that opens a menu of its choices, the
/// stepper (26 px, − and + either side of the value), the search field (30 px, a magnifier and the words), and the switch (the theme's
/// <c>Ag1Switch</c>). Each has an automation id and a name; each reaches the keyboard.
/// </summary>
internal static class SettingsControls
{
    /// <summary>
    /// A bordered dropdown showing <paramref name="choices"/>[<paramref name="selected"/>]; choosing another calls <paramref name="chosen"/>
    /// with its index, and the dropdown shows it at once.
    /// </summary>
    public static Button Dropdown(IReadOnlyList<string> choices, int selected, Action<int> chosen, double width, string automationId, string name, Func<int, string>? optionId = null)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(chosen);
        var words = new TextBlock { Style = SettingsParts.Style("Ag1TextInterface"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
        var content = new Grid { ColumnSpacing = 8 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(words);
        // The chevron is drawn as the combo box's own (fonts, levels, the backend) is: ten pixels, its end twelve in from the edge, so
        // a dropdown and a combo box in one panel show the same arrow in the same place.
        Microsoft.UI.Xaml.Shapes.Path chevron = SettingsNav.Icon(SettingsNav.ChevronIcon, 10);
        chevron.Stretch = Stretch.Uniform;
        chevron.Margin = new Thickness(0, 0, 3, 0);
        Grid.SetColumn(chevron, 1);
        content.Children.Add(chevron);
        var button = new Button { Style = SettingsParts.Style("Ag1SettingsDropdown"), Content = content, Width = width };
        AutomationProperties.SetAutomationId(button, automationId);
        int current = selected;
        void Show()
        {
            words.Text = current >= 0 && current < choices.Count ? choices[current] : string.Empty;
            AutomationProperties.SetName(button, name + ": " + words.Text);
        }

        Show();
        button.Click += (_, _) =>
        {
            var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
            for (int index = 0; index < choices.Count; index++)
            {
                int at = index;
                var item = new RadioMenuFlyoutItem { Text = choices[index], IsChecked = index == current, GroupName = automationId };
                AutomationProperties.SetAutomationId(item, automationId + "." + (optionId?.Invoke(index) ?? index.ToString(CultureInfo.InvariantCulture)));
                AutomationProperties.SetName(item, choices[index]);
                item.Click += (_, _) =>
                {
                    if (at != current)
                    {
                        current = at;
                        Show();
                        chosen(at);
                    }
                };
                menu.Items.Add(item);
            }

            menu.ShowAt(button);
        };
        return button;
    }

    /// <summary>Sets what a dropdown made by <see cref="Dropdown"/> shows without calling its handler: the choice made elsewhere.</summary>
    public static void Reshow(Button dropdown, string words)
    {
        ArgumentNullException.ThrowIfNull(dropdown);
        if (dropdown.Content is Grid { Children: [TextBlock shown, ..] })
        {
            shown.Text = words;
        }
    }

    /// <summary>
    /// A stepper: − and + either side of <paramref name="value"/> between <paramref name="minimum"/> and <paramref name="maximum"/>; each step
    /// calls <paramref name="changed"/> with the new value, and the arrow keys step too while either button has the focus.
    /// </summary>
    public static Border Stepper(int value, int minimum, int maximum, Action<int> changed, string automationId, string name)
    {
        ArgumentNullException.ThrowIfNull(changed);
        int current = Math.Clamp(value, minimum, maximum);
        var shown = new TextBlock { Style = SettingsParts.Style("Ag1TextInterface"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(shown, Microsoft.UI.Xaml.FontNumeralAlignment.Tabular);
        AutomationProperties.SetAutomationId(shown, automationId + ".value");
        AutomationProperties.SetLiveSetting(shown, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Button less = Step("−", "Smaller: " + name, automationId + ".less");
        Button more = Step("+", "Larger: " + name, automationId + ".more");
        void Show()
        {
            shown.Text = current.ToString(CultureInfo.InvariantCulture);
            AutomationProperties.SetName(shown, name + ": " + shown.Text);
            less.IsEnabled = current > minimum;
            more.IsEnabled = current < maximum;
        }

        void Move(int by)
        {
            int next = Math.Clamp(current + by, minimum, maximum);
            if (next != current)
            {
                current = next;
                Show();
                changed(next);
            }
        }

        less.Click += (_, _) => Move(-1);
        more.Click += (_, _) => Move(1);
        foreach (Button button in new[] { less, more })
        {
            button.KeyDown += (_, args) =>
            {
                if (args.Key is Windows.System.VirtualKey.Up or Windows.System.VirtualKey.Right)
                {
                    args.Handled = true;
                    Move(1);
                }
                else if (args.Key is Windows.System.VirtualKey.Down or Windows.System.VirtualKey.Left)
                {
                    args.Handled = true;
                    Move(-1);
                }
            };
        }

        Show();
        var value44 = new Border { Width = 44, BorderBrush = SettingsParts.Brush("Ag1ControlBorderBrush"), BorderThickness = new Thickness(1, 0, 1, 0), Child = shown };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(less);
        row.Children.Add(value44);
        row.Children.Add(more);
        var frame = new Border { BorderBrush = SettingsParts.Brush("Ag1ControlBorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Height = 32, Child = row };
        AutomationProperties.SetAutomationId(frame, automationId);
        AutomationProperties.SetName(frame, name);
        return frame;
    }

    /// <summary>A search field: a 30 px well with the edge colour, a 14 px magnifier and the words; <paramref name="typed"/> follows each change.</summary>
    public static Border Search(string placeholder, Action<string> typed, string automationId, out TextBox box)
    {
        ArgumentNullException.ThrowIfNull(typed);
        var field = new TextBox
        {
            PlaceholderText = placeholder,
            BorderThickness = new Thickness(0),
            Background = SettingsParts.Brush("Ag1TransparentBrush"),
            Padding = new Thickness(0, 4, 0, 4),
            MinWidth = 0,
            MinHeight = 32,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontSize = 13,
        };
        foreach (string key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused", "TextControlElevationBorderBrush", "TextControlElevationBorderFocusedBrush" })
        {
            field.Resources[key] = SettingsParts.Brush("Ag1TransparentBrush");
        }

        field.Resources["TextControlPlaceholderForeground"] = SettingsParts.Brush("Ag1SubtleForegroundBrush");
        field.Resources["TextControlPlaceholderForegroundPointerOver"] = SettingsParts.Brush("Ag1SubtleForegroundBrush");
        field.Resources["TextControlPlaceholderForegroundFocused"] = SettingsParts.Brush("Ag1SubtleForegroundBrush");
        AutomationProperties.SetAutomationId(field, automationId);
        AutomationProperties.SetName(field, placeholder);
        field.TextChanged += (_, _) => typed(field.Text);
        var content = new Grid { ColumnSpacing = 8, Padding = new Thickness(12, 0, 8, 0) };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Microsoft.UI.Xaml.Shapes.Path icon = SettingsNav.Icon(SettingsNav.SearchIcon, 14);
        icon.Stretch = Stretch.Uniform;
        icon.Stroke = SettingsParts.Brush("Ag1SubtleForegroundBrush");
        content.Children.Add(icon);
        Grid.SetColumn(field, 1);
        content.Children.Add(field);
        var well = new Border
        {
            MinHeight = 34,
            Background = SettingsParts.Brush("Ag1TransparentBrush"),
            BorderBrush = SettingsParts.Brush("Ag1ControlBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Child = content,
        };
        field.GotFocus += (_, _) => well.BorderBrush = SettingsParts.Brush("Ag1FocusBrush");
        field.LostFocus += (_, _) => well.BorderBrush = SettingsParts.Brush("Ag1ControlBorderBrush");
        box = field;
        return well;
    }

    /// <summary>The theme's switch, without words of its own: its row says what it does.</summary>
    public static ToggleSwitch Switch(bool on, string automationId, string name, Action<bool> toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        var toggle = new ToggleSwitch { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty, IsOn = on };
        AutomationProperties.SetAutomationId(toggle, automationId);
        AutomationProperties.SetName(toggle, name);
        toggle.Toggled += (_, _) => toggled(toggle.IsOn);
        return toggle;
    }

    private static Button Step(string glyph, string name, string automationId)
    {
        var button = new Button
        {
            Style = SettingsParts.Style("Ag1ButtonBase"),
            Content = new TextBlock { Text = glyph, Style = SettingsParts.Style("Ag1TextBody"), Foreground = SettingsParts.Brush("Ag1MutedForegroundBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Width = 26,
            Height = 26,
            MinHeight = 0,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, name);
        return button;
    }
}
