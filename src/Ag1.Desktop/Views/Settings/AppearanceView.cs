using System.Globalization;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Theming;
using Ag1.Desktop.Views.Transcript;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Appearance (the v13 board, 2026-12-03: "I need to be able to customize the UI myself, font size and overall sizes"): the colour theme;
/// the interface size, the conversation's and code's text sizes and the density; the two fonts and ligatures in code; the width of the
/// conversation, less motion and leaving the window out of screenshots; and a small live preview. Each change is kept in the display
/// preferences at once; the window applies it (<see cref="AppearanceApplier"/>). "Reset to defaults" puts every one back.
/// </summary>
internal sealed class AppearanceView : UserControl, ISettingsTopicView
{
    private readonly StackPanel _page = new();
    private readonly Button _reset = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Reset to defaults" };
    private readonly TextBlock _captureNote = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), Margin = new Thickness(8, 8, 8, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private ShellContext? _context;

    public AppearanceView()
    {
        Content = _page;
        AutomationProperties.SetAutomationId(_reset, "settings.appearance.reset");
        AutomationProperties.SetName(_reset, "Reset every appearance setting to its default");
        AutomationProperties.SetLiveSetting(_captureNote, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_captureNote, "settings.capture.note");
        _reset.Click += (_, _) => Reset();
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => _reset;

    public bool NeedsHost => false;

    private ToggleSwitch? _thinking;

    private DisplayPreferences Preferences => _context!.Preferences;

    private Appearance Look => Preferences.Appearance;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        Build();
    }

    public Task ShowAsync(string page)
    {
        if (_thinking is { } toggle)
        {
            toggle.IsOn = !Preferences.ThinkingHidden;
        }

        return Task.CompletedTask;
    }

    public void Left() => _captureNote.Visibility = Visibility.Collapsed;

    /// <summary>Makes the page from the preferences as they stand.</summary>
    private void Build()
    {
        _page.Children.Clear();
        _page.Children.Add(SettingsParts.Lead("Make AG1 Sharp look and read the way you like."));
        _page.Children.Add(SettingsParts.Group("Theme", Theme()));
        _thinking = SettingsControls.Switch(!Preferences.ThinkingHidden, "settings.thinking", "Show model thinking", on => _context?.ShowThinking(on));
        _page.Children.Add(SettingsParts.Group("Conversation",
            SettingsParts.Setting("Time of day greetings", "Vary the heading when you start a chat.", SettingsControls.Switch(Preferences.VaryGreetings, "settings.greetings", "Time of day greetings", on => Preferences.VaryGreetings = on)),
            SettingsParts.Setting("Show model thinking", "Show the reasoning a model shares, including in earlier replies. You’ll still see when it’s working if you turn this off.", _thinking)));
        _page.Children.Add(SettingsParts.Group(
            "Size",
            SettingsParts.Setting("Interface size", "Scales everything: text, rows, buttons and spacing.", ScaleSlider()),
            SettingsParts.Setting("Text size", "The size of conversation text, in pixels.", SettingsControls.Stepper(Look.TextSize, Appearance.MinText, Appearance.MaxText, size => Change(Look with { TextSize = size }), "settings.text-size", "Text size of the conversation, in pixels")),
            SettingsParts.Setting("Code text size", "Code blocks, commands and diffs, in pixels.", SettingsControls.Stepper(Look.CodeSize, Appearance.MinCode, Appearance.MaxCode, size => Change(Look with { CodeSize = size }), "settings.code-size", "Text size of code, in pixels")),
            SettingsParts.Setting("Density", "How much space rows and lists take. Takes full effect when AG1 Sharp next starts.", DensityChoice())));
        _page.Children.Add(SettingsParts.Group(
            "Fonts",
            SettingsParts.Setting("Interface font", "Takes full effect when AG1 Sharp next starts; the conversation changes at once.", Font(code: false)),
            SettingsParts.Setting("Code font", "Code blocks, commands and diffs.", Font(code: true)),
            SettingsParts.Setting("Ligatures in code", "Join characters such as -> and != into one symbol, where the code font has them.", SettingsControls.Switch(Look.Ligatures, "settings.ligatures", "Ligatures in code", on => Change(Look with { Ligatures = on })))));
        _page.Children.Add(SettingsParts.Group(
            "Layout and motion",
            SettingsParts.Setting("Width of the conversation", "How wide messages may grow in a large window.", WidthChoice()),
            SettingsParts.Setting("Reduce motion", "Turn off animations. Windows' own setting for less motion is followed either way.", SettingsControls.Switch(Look.ReduceMotion, "settings.reduce-motion", "Reduce motion", on => Change(Look with { ReduceMotion = on }))),
            SettingsParts.Setting("Hide this window from screenshots", "Ask Windows to exclude this window from supported screen captures and recordings.", Capture())));
        _page.Children.Add(_captureNote);
        _page.Children.Add(SettingsParts.Heading("Preview"));
        _page.Children.Add(Preview());
    }

    private void Change(Appearance appearance) => Preferences.Appearance = appearance;

    /// <summary>Offer the same choices as the command palette. Graphite remains the default.</summary>
    private Grid Theme()
    {
        ThemeChoice[] offered = Enum.GetValues<ThemeChoice>();
        Button choice = SettingsControls.Dropdown(
            [.. offered.Select(static theme => theme == ThemeChoice.System ? "Follow Windows" : theme.ToString())],
            Array.IndexOf(offered, Preferences.Theme),
            index => _context?.Commands.ChooseTheme(offered[index]),
            SettingsParts.ChoiceWidth,
            "settings.theme",
            "Colour theme",
            optionId: index => offered[index] switch
            {
                ThemeChoice.Graphite => "graphite",
                ThemeChoice.Tokyo => "tokyo",
                ThemeChoice.Light => "light",
                ThemeChoice.System => "system",
                _ => throw new InvalidOperationException("Unknown theme."),
            });
        return SettingsParts.Setting("Colour theme", "Use a fixed theme or follow the Windows colour setting.", choice);
    }

    /// <summary>
    /// The interface size: a slider from 80 % to 150 % in steps of 5 %, "Smaller" and "Larger" at its ends and the size at its right. A drag
    /// is applied when it ends, so the window does not grow under the pointer; the keyboard's steps apply at once.
    /// </summary>
    private StackPanel ScaleSlider()
    {
        var value = new TextBlock { Style = SettingsParts.Style("Ag1TextInterface"), Width = 44, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        var slider = new Slider
        {
            Minimum = Appearance.MinScale,
            Maximum = Appearance.MaxScale,
            StepFrequency = Appearance.ScaleStep,
            SmallChange = Appearance.ScaleStep,
            LargeChange = Appearance.ScaleStep * 4,
            SnapsTo = SliderSnapsTo.StepValues,
            IsThumbToolTipEnabled = false,
            Width = 168,
            VerticalAlignment = VerticalAlignment.Center,
            Value = Look.InterfaceScale,
        };
        foreach ((string key, string brush) in new[]
        {
            ("SliderTrackFill", "Ag1StrongBorderBrush"), ("SliderTrackFillPointerOver", "Ag1StrongBorderBrush"), ("SliderTrackFillPressed", "Ag1StrongBorderBrush"),
            ("SliderTrackValueFill", "Ag1SoftForegroundBrush"), ("SliderTrackValueFillPointerOver", "Ag1ForegroundBrush"), ("SliderTrackValueFillPressed", "Ag1ForegroundBrush"),
            ("SliderThumbBackground", "Ag1SwitchKnobBrush"), ("SliderThumbBackgroundPointerOver", "Ag1SwitchKnobBrush"), ("SliderThumbBackgroundPressed", "Ag1SwitchKnobBrush"),
            ("SliderOuterThumbBackground", "Ag1SwitchKnobBrush"),
        })
        {
            slider.Resources[key] = SettingsParts.Brush(brush);
        }

        AutomationProperties.SetAutomationId(slider, "settings.interface-size");
        AutomationProperties.SetName(slider, "Interface size, in percent");
        bool dragging = false;
        void Show() => value.Text = ((int)slider.Value).ToString(CultureInfo.InvariantCulture) + " %";
        void Keep() => Change(Look with { InterfaceScale = Appearance.ClampScale((int)Math.Round(slider.Value)) });
        slider.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => dragging = true), handledEventsToo: true);
        slider.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) =>
        {
            dragging = false;
            Keep();
        }), handledEventsToo: true);
        slider.PointerCaptureLost += (_, _) =>
        {
            dragging = false;
            Keep();
        };
        slider.ValueChanged += (_, _) =>
        {
            Show();
            if (!dragging)
            {
                Keep();
            }
        };
        Show();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(End("Smaller"));
        row.Children.Add(slider);
        row.Children.Add(End("Larger"));
        row.Children.Add(value);
        return row;
    }

    private static TextBlock End(string words)
    {
        var end = new TextBlock { Text = words, Style = SettingsParts.Style("Ag1TextHelp"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(end, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return end;
    }

    private Button DensityChoice()
    {
        Presentation.Design.Density[] all = Enum.GetValues<Presentation.Design.Density>();
        return SettingsControls.Dropdown([.. all.Select(static density => density.ToString())], Array.IndexOf(all, Look.Density), index => Change(Look with { Density = all[index] }), SettingsParts.ChoiceWidth, "settings.density", "Density");
    }

    private Button WidthChoice()
    {
        ConversationWidth[] all = Enum.GetValues<ConversationWidth>();
        return SettingsControls.Dropdown([.. all.Select(Appearance.WordsOf)], Array.IndexOf(all, Look.Width), index => Change(Look with { Width = all[index] }), SettingsParts.ChoiceWidth, "settings.width", "Width of the conversation");
    }

    /// <summary>A font: the bundled one first, then those installed on this PC, typed to find one in a long list.</summary>
    private ComboBox Font(bool code)
    {
        string chosen = code ? Look.CodeFont : Look.InterfaceFont;
        IReadOnlyList<string> offered = code ? FontChoices.Code(LiveAppearance.Installed, chosen) : FontChoices.Interface(LiveAppearance.Installed, chosen);
        var fonts = new ComboBox { Style = SettingsParts.Style("Ag1SettingsComboBox"), ItemsSource = offered, Width = SettingsParts.ChoiceWidth, HorizontalAlignment = HorizontalAlignment.Right, IsTextSearchEnabled = true };
        fonts.SelectedIndex = offered.ToList().FindIndex(font => string.Equals(font, chosen, StringComparison.OrdinalIgnoreCase));
        AutomationProperties.SetAutomationId(fonts, code ? "settings.code-font" : "settings.interface-font");
        AutomationProperties.SetName(fonts, code ? "Code font" : "Interface font");
        fonts.SelectionChanged += (_, _) =>
        {
            if (fonts.SelectedItem is string font)
            {
                Change(code ? Look with { CodeFont = font } : Look with { InterfaceFont = font });
            }
        };
        return fonts;
    }

    /// <summary>"Hide this window from screenshots": kept with the display preferences and applied to this window at once.</summary>
    private ToggleSwitch Capture()
    {
        ToggleSwitch? toggle = null;
        bool Effective() => Preferences.HideFromCapture && !Preferences.CaptureUnavailable;
        toggle = SettingsControls.Switch(Effective(), "access.capture", "Hide this window from screenshots and recordings", on =>
        {
            if (_context is not { } context || Effective() == on)
            {
                return;
            }

            bool unseen = UnseenWindow.Requested(Environment.GetEnvironmentVariable(Ag1.Contracts.Ipc.HostEnvironment.DataDirectoryVariable), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            if (!unseen && !CaptureExclusion.Set(context.Commands.Handle, on))
            {
                toggle!.IsOn = Effective();
                _captureNote.Text = on
                    ? "Windows could not hide this window. It may appear in screenshots and recordings."
                    : "Windows could not turn off screenshot protection. The previous setting is unchanged.";
            }
            else
            {
                Preferences.CaptureUnavailable = false;
                Preferences.HideFromCapture = on;
                _captureNote.Text = Preferences.SaveFailed ? "The change could not be saved for next time."
                    : unseen ? "Saved. This hidden window cannot verify screenshot protection."
                    : "Saved. It applies to this window now.";
            }

            _captureNote.Visibility = Visibility.Visible;
        });
        return toggle;
    }

    /// <summary>A message, a work line and an answer with code, in the conversation's own type: each change shows here at once.</summary>
    private static Border Preview()
    {
        var stack = new StackPanel { Spacing = 8, Padding = new Thickness(16, 16, 16, 16) };
        var asked = new Border { Background = SettingsParts.Brush("Ag1MutedBrush"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), HorizontalAlignment = HorizontalAlignment.Left };
        asked.Child = ReadingType.Body(new TextBlock { Text = "Sort the notes by date and put a summary on top.", Style = SettingsParts.Style("Ag1TextBase"), TextWrapping = TextWrapping.Wrap });
        stack.Children.Add(asked);
        var worked = ReadingType.Body(new TextBlock { Style = SettingsParts.Style("Ag1TextBase"), Foreground = SettingsParts.Brush("Ag1MutedForegroundBrush"), TextWrapping = TextWrapping.Wrap });
        SettingsParts.Dotted(worked, ["Worked for 38s", "read 2 files, edited NOTES.md"]);
        stack.Children.Add(worked);
        var answer = ReadingType.Body(new RichTextBlock { TextWrapping = TextWrapping.Wrap, Foreground = SettingsParts.Brush("Ag1ForegroundBrush") });
        var paragraph = new Paragraph();
        paragraph.Inlines.Add(new Run { Text = "The twelve notes are sorted newest first, and the summary is at the top of " });
        paragraph.Inlines.Add(ReadingType.Inline(new Run { Text = "NOTES.md" }));
        paragraph.Inlines.Add(new Run { Text = "." });
        answer.Blocks.Add(paragraph);
        stack.Children.Add(answer);
        var code = new Border { Background = SettingsParts.Brush("Ag1CodeSurfaceBrush"), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 8) };
        code.Child = ReadingType.Block(new TextBlock { Text = "notes.Sort((a, b) => b.Date != a.Date ? -1 : 1);", Style = SettingsParts.Style("Ag1TextCode"), TextWrapping = TextWrapping.NoWrap });
        stack.Children.Add(code);
        AutomationProperties.SetName(stack, "Preview of the conversation's text and code");
        var panel = new Border { Style = SettingsParts.Style("Ag1SettingsList"), Child = stack };
        return panel;
    }

    /// <summary>Every setting of the page back to its default, the window's at once, and the page made anew to show them.</summary>
    private void Reset()
    {
        if (_context is not { } context)
        {
            return;
        }

        Preferences.Appearance = Appearance.Default;
        Preferences.VaryGreetings = false;
        context.ShowThinking(true);
        if (Preferences.Theme != ThemeChoice.Graphite)
        {
            context.Commands.ChooseTheme(ThemeChoice.Graphite);
        }

        if (Preferences.HideFromCapture)
        {
            Preferences.HideFromCapture = false;
            _ = CaptureExclusion.Set(context.Commands.Handle, hidden: false);
        }

        Build();
    }
}
