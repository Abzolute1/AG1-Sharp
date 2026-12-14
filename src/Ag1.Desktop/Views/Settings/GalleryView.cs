using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// The gallery of a debug build (<c>AG1S_DESKTOP_SAMPLES=1</c>): every control of the theme in every state side by side, each state
/// held with the control's own visual states so it can be checked against the depth research by eye: rest, hover, pressed, focus (the
/// keyboard's, given to the one sample named so) and disabled; then the surface ladder and the type ramp.
/// </summary>
internal sealed class GalleryView : UserControl, ISettingsTopicView
{
    private static readonly string[] States = ["Normal", "PointerOver", "Pressed", "Focus", "Disabled"];
    private static readonly string[] Precisions = ["q8_0", "f16"];
    private static readonly string[] Modes = ["Auto", "Lean", "Roomy"];
    private readonly List<(Control Control, string State)> _held = [];
    private Control? _focus;

    public GalleryView()
    {
        var page = new StackPanel();
        page.Children.Add(SettingsParts.Lead("Every control in every state: rest, under the pointer, pressed, with the keyboard's focus, and disabled."));
        page.Children.Add(SettingsParts.Heading("Buttons", first: true));
        page.Children.Add(Row("secondary", () => new Button { Content = "Replace key", Style = SettingsParts.Style("Ag1SecondaryButton") }));
        page.Children.Add(Row("primary", () => new Button { Content = "Save key", Style = SettingsParts.Style("Ag1PrimaryButton") }));
        page.Children.Add(Row("quiet", () => new Button { Content = "Cancel", Style = SettingsParts.Style("Ag1TextButton") }));
        page.Children.Add(Row("icon", () => new Button { Style = SettingsParts.Style("Ag1IconButton"), Content = new Polyline { Width = 16, Height = 16, Points = [new(10, 3.5), new(5.5, 8), new(10, 12.5)], Stroke = SettingsParts.Brush("Ag1MutedForegroundBrush"), StrokeThickness = 1.2 } }));
        page.Children.Add(SettingsParts.Heading("Fields"));
        page.Children.Add(Row("field", () => new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), Text = "90,000", Width = 104 }, focusState: "Focused"));
        page.Children.Add(Row("key", () => new PasswordBox { Style = SettingsParts.Style("Ag1SettingsField"), Password = "not a real key", Width = 104 }, focusState: "Focused"));
        page.Children.Add(Row("choice", () => new ComboBox { Style = SettingsParts.Style("Ag1SettingsComboBox"), ItemsSource = Precisions, SelectedIndex = 0, Width = 104 }));
        page.Children.Add(SettingsParts.Heading("Choices"));
        page.Children.Add(Row("switch-off", () => new ToggleSwitch { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty }));
        page.Children.Add(Row("switch-on", () => new ToggleSwitch { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty, IsOn = true }));
        page.Children.Add(Row("segment", Segment));
        page.Children.Add(Row("slider", () => new Slider { Minimum = 0, Maximum = 100, Value = 40, Width = 104 }));
        page.Children.Add(SettingsParts.Heading("Rows"));
        page.Children.Add(Row("nav", () => new Button { Style = SettingsParts.Style("Ag1SettingsNav"), Content = "Usage and cost", Width = 104 }));
        page.Children.Add(Row("nav-shown", () => new Button { Style = SettingsParts.Style("Ag1SettingsNavShown"), Content = "Providers", Width = 104 }));
        page.Children.Add(Row("list-row", () => new Button { Style = SettingsParts.Style("Ag1SettingsRow"), Content = "Qwen 3.6 27B", Width = 104, Height = 44 }));
        page.Children.Add(SettingsParts.Heading("Surfaces"));
        page.Children.Add(Ladder());
        page.Children.Add(SettingsParts.Heading("Type"));
        page.Children.Add(Ramp());

        // Last, so the bottom of the page shows them still: a chosen segment enabled and unavailable, and the designed states.
        page.Children.Add(SettingsParts.Heading("Chosen, enabled and unavailable"));
        page.Children.Add(Segments());
        page.Children.Add(SettingsParts.Heading("States"));
        page.Children.Add(StillLoading());
        page.Children.Add(SettingsStates.Empty("No models yet", "Add a .gguf model file you already have, or download a recommended one.", "gallery.state.empty", SettingsStates.EmptyIcon, "Download a model", static () => { }));
        page.Children.Add(SettingsStates.Failed("The background service did not answer in time.", static () => { }, "Your models could not be read"));
        page.Children.Add(SettingsStates.Message(SettingsStates.OfflineIcon, "Not connected to the background service", "These settings live in AG1 Sharp's background service on this PC. Nothing you changed is lost.", "gallery.state.offline", "Connect", static () => { }));
        page.Children.Add(Problem());
        Content = page;
        Loaded += (_, _) => Hold();
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => null;

    public bool NeedsHost => false;

    public void Attach(ShellContext context)
    {
    }

    public Task ShowAsync(string page)
    {
        Hold();
        return Task.CompletedTask;
    }

    public void Left()
    {
    }

    /// <summary>Puts every sample in its state; the focus sample is left for the keyboard.</summary>
    private void Hold()
    {
        if (_focus is { } focus)
        {
            DispatcherQueue.TryEnqueue(() => focus.Focus(FocusState.Keyboard));
        }

        foreach ((Control control, string state) in _held)
        {
            _ = VisualStateManager.GoToState(control, state, useTransitions: false);
        }
    }

    /// <summary>One control in the five states, each under its state's name.</summary>
    private Grid Row(string name, Func<Control> make, string? focusState = null)
    {
        var row = new Grid { ColumnSpacing = 16, Margin = new Thickness(0, 12, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.Children.Add(new TextBlock { Text = name, Style = SettingsParts.Style("Ag1TextHelp"), VerticalAlignment = VerticalAlignment.Center });
        for (int index = 0; index < States.Length; index++)
        {
            string state = States[index];
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
            Control control = make();
            control.HorizontalAlignment = HorizontalAlignment.Left;
            control.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(control, "gallery." + name + "." + state);
            AutomationProperties.SetName(control, name + ", " + state);
            if (string.Equals(state, "Disabled", StringComparison.Ordinal))
            {
                control.IsEnabled = false;
            }
            else if (string.Equals(state, "Focus", StringComparison.Ordinal))
            {
                _focus ??= control;
                if (focusState is not null)
                {
                    _held.Add((control, focusState));
                }
            }
            else if (!string.Equals(state, "Normal", StringComparison.Ordinal))
            {
                _held.Add((control, state));
            }

            Grid.SetColumn(control, index + 1);
            row.Children.Add(control);
        }

        return row;
    }

    /// <summary>The loading state held still, so the gallery can be compared by eye and captured: its ring stopped at a quarter turn.</summary>
    private static StackPanel StillLoading()
    {
        StackPanel loading = SettingsStates.Loading("Reading your models and this PC…");
        if (loading.Children[0] is ProgressRing ring)
        {
            ring.IsActive = false;
            Microsoft.UI.Xaml.Shapes.Path still = SettingsNav.Icon("M8,2 A6,6 0 0 1 14,8", 16);
            still.Stroke = SettingsParts.Brush("Ag1ForegroundBrush");
            still.StrokeThickness = 1.6;
            loading.Children[0] = still;
        }

        return loading;
    }

    /// <summary>A row's state line, fine and with a problem: no colour, the outline mark and the primary colour for the problem.</summary>
    private static StackPanel Problem()
    {
        var lines = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        var fine = new StateLine(new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine") });
        fine.Show("Fits on the graphics card", Presentation.Pages.StateTone.Fine);
        var problem = new StateLine(new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine") });
        problem.Show("Too large for the graphics card: 18 GB would run on the processor, much slower", Presentation.Pages.StateTone.Problem);
        lines.Children.Add(fine);
        lines.Children.Add(problem);
        return lines;
    }

    /// <summary>The same segmented choice enabled and disabled, Auto chosen in both: raised either way, the disabled one's words dimmed.</summary>
    private static StackPanel Segments()
    {
        var both = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Margin = new Thickness(0, 12, 0, 0) };
        both.Children.Add(Segment());
        ContentControl unavailable = Segment();
        unavailable.IsEnabled = false;
        both.Children.Add(unavailable);
        return both;
    }

    private static ContentControl Segment()
    {
        var choices = new RadioButtons { MaxColumns = 3 };
        foreach (string word in Modes)
        {
            choices.Items.Add(new RadioButton { Content = word, Style = SettingsParts.Style("Ag1ChoiceRadio"), IsChecked = string.Equals(word, "Auto", StringComparison.Ordinal) });
        }

        return new ContentControl { Content = new Border { Style = SettingsParts.Style("Ag1SegmentFrame"), Child = choices }, IsTabStop = false };
    }

    private static StackPanel Ladder()
    {
        var ladder = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
        foreach (string key in new[] { "Ag1SidebarBrush", "Ag1BackgroundBrush", "Ag1RowHoverBrush", "Ag1RowPressedBrush", "Ag1ControlBrush", "Ag1ControlHoverBrush" })
        {
            var swatch = new StackPanel { Spacing = 4 };
            swatch.Children.Add(new Border { Width = 72, Height = 40, CornerRadius = new CornerRadius(6), Background = SettingsParts.Brush(key), BorderBrush = SettingsParts.Brush("Ag1FaintBorderBrush"), BorderThickness = new Thickness(1) });
            swatch.Children.Add(new TextBlock { Text = key.Replace("Ag1", string.Empty, StringComparison.Ordinal).Replace("Brush", string.Empty, StringComparison.Ordinal), Style = SettingsParts.Style("Ag1TextHelp") });
            ladder.Children.Add(swatch);
        }

        return ladder;
    }

    private static StackPanel Ramp()
    {
        var ramp = new StackPanel { Spacing = 8, Margin = new Thickness(0, 12, 0, 0) };
        foreach ((string style, string words) in new[]
        {
            ("Ag1TextPageTitle", "Page title 24/32 semibold"), ("Ag1TextHeading", "Section heading 16/24 semibold"), ("Ag1TextName", "Row name and label 14/20 medium"),
            ("Ag1TextLead", "Lead and description 14/20"), ("Ag1TextInterface", "Nav, tabs and menus 13/20"), ("Ag1TextRowLine", "A row's quiet line 13/20"), ("Ag1TextHelp", "Help and meta 12/16"),
        })
        {
            ramp.Children.Add(new TextBlock { Text = words, Style = SettingsParts.Style(style) });
        }

        return ramp;
    }
}
