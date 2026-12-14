using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Connections → GitHub: what the token is for, then GitHub in one thin frame as the boards draw a provider. With a token:
/// "Connected", Replace and Remove; without: "Not connected" and Add token. Add or Replace opens the token's field in place on the raised
/// fill, with "Where do I find my token?" opening GitHub's token page. The token's box is read once when Save or Enter sends it, emptied
/// at once, and emptied when the topic is left; it is never bound, named, logged or copied.
/// </summary>
internal sealed class GitHubView : UserControl, ISettingsTopicView
{
    private readonly StackPanel _page = new();
    private readonly TextBlock _readOnly = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel _body = new();
    private readonly StackPanel _row;
    private readonly Border _frame;
    private readonly TextBlock _state = new() { Style = SettingsParts.Style("Ag1SettingsLine") };
    private readonly Button _add = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Add token" };
    private readonly Button _replace = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Replace" };
    private readonly Button _remove = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Remove" };
    private readonly StackPanel _field = new() { Margin = (Thickness)Application.Current.Resources["Ag1SettingsUnderMark"] };
    private readonly PasswordBox _token = new() { Style = SettingsParts.Style("Ag1SettingsField"), PlaceholderText = "Paste your token" };
    private readonly Button _save = new() { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Save token" };
    private readonly Button _cancel = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Cancel" };
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1TextInterface"), Margin = (Thickness)Application.Current.Resources["Ag1SettingsUnderMarkNote"], TextWrapping = TextWrapping.Wrap };
    private ShellContext? _context;
    private GitHubViewModel? _model;

    public GitHubView(string heading = "Account")
    {
        _page.Children.Add(SettingsParts.Lead(GitHubViewModel.Lead));
        _page.Children.Add(_readOnly);
        _page.Children.Add(SettingsParts.Heading(heading, first: true));
        _page.Children.Add(_body);
        _row = Row();
        _frame = SettingsParts.Frame([_row]);
        Content = _page;
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => null;

    public bool NeedsHost => true;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Presentation.Shell.ShellViewModel.Settings), StringComparison.Ordinal))
            {
                Follow();
            }
        };
        Follow();
    }

    public Task ShowAsync(string page)
    {
        Follow();
        return _model?.LoadAsync(CancellationToken.None) ?? Task.CompletedTask;
    }

    public void Left()
    {
        _token.Password = string.Empty;
        if (_model is { } model)
        {
            model.IsAdding = false;
            model.ClearNote();
        }
    }

    private StackPanel Row()
    {
        var head = new Grid { Height = 60, Padding = new Thickness(16, 0, 16, 0), ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Mark());
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = "GitHub", Style = SettingsParts.Style("Ag1SettingsName") });
        words.Children.Add(_state);
        Grid.SetColumn(words, 1);
        head.Children.Add(words);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(_add);
        buttons.Children.Add(_replace);
        buttons.Children.Add(_remove);
        Grid.SetColumn(buttons, 2);
        head.Children.Add(buttons);
        AutomationProperties.SetAutomationId(_state, "secrets.provider.github.state");
        AutomationProperties.SetAutomationId(_add, "secrets.provider.github.add");
        AutomationProperties.SetName(_add, "Add a GitHub token");
        AutomationProperties.SetAutomationId(_replace, "secrets.provider.github.replace");
        AutomationProperties.SetName(_replace, "Replace the GitHub token");
        AutomationProperties.SetAutomationId(_remove, "secrets.provider.github.remove");
        AutomationProperties.SetName(_remove, "Remove the GitHub token; AG1 Sharp asks you first");
        _add.Click += (_, _) => Open();
        _replace.Click += (_, _) => Open();
        _remove.Click += (_, _) => Faults.Run(() => _model?.RemoveAsync(CancellationToken.None) ?? Task.CompletedTask);

        FillField();

        var row = new StackPanel();
        row.Children.Add(head);
        row.Children.Add(_field);
        row.Children.Add(_note);
        AutomationProperties.SetAutomationId(row, "connections.github");
        return row;
    }

    /// <summary>The token's field, opened in place: the box, Save token and Cancel, and where to find a token.</summary>
    private void FillField()
    {
        _field.Children.Add(new TextBlock { Text = "Token", Style = SettingsParts.Style("Ag1SettingsLabel") });
        // As the providers' key field: it starts on the name above (the under-mark indent) and narrows with the column.
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = SettingsParts.FieldWidth });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_save, 1);
        Grid.SetColumn(_cancel, 2);
        line.Children.Add(_token);
        line.Children.Add(_save);
        line.Children.Add(_cancel);
        _field.Children.Add(line);
        var help = new TextBlock { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap };
        help.Inlines.Add(new Run { Text = GitHubViewModel.Help + " " });
        var link = new Hyperlink { NavigateUri = GitHubViewModel.TokenPage, Foreground = SettingsParts.Brush("Ag1MutedForegroundBrush") };
        link.Inlines.Add(new Run { Text = "Where do I find my token?" });
        AutomationProperties.SetName(link, "Where do I find my token? Opens GitHub's token page");
        AutomationProperties.SetAutomationId(link, "secrets.provider.github.page");
        help.Inlines.Add(link);
        _field.Children.Add(help);
        AutomationProperties.SetAutomationId(_token, "secrets.provider.github.value");
        AutomationProperties.SetName(_token, "GitHub token: sent once, never shown again");
        AutomationProperties.SetAutomationId(_save, "secrets.provider.github.save");
        AutomationProperties.SetName(_save, "Save the GitHub token");
        AutomationProperties.SetAutomationId(_cancel, "secrets.provider.github.cancel");
        AutomationProperties.SetAutomationId(_note, "secrets.provider.github.note");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        _save.Click += (_, _) => Send();
        _token.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Enter)
            {
                args.Handled = true;
                Send();
            }
        };
        _cancel.Click += (_, _) =>
        {
            _token.Password = string.Empty;
            _model?.Toggle();
        };
    }

    /// <summary>A quiet mark in the 32 px slot: a branch, drawn in the subtle colour, as no brand mark is shipped.</summary>
    private static Border Mark()
    {
        var canvas = new Canvas { Width = 16, Height = 16 };
        foreach ((double x, double y) in new[] { (3.0, 1.5), (3.0, 11.5), (10.0, 4.0) })
        {
            var node = new Ellipse { Width = 3.5, Height = 3.5, Stroke = SettingsParts.Brush("Ag1SubtleForegroundBrush"), StrokeThickness = 1.2 };
            Canvas.SetLeft(node, x);
            Canvas.SetTop(node, y);
            canvas.Children.Add(node);
        }

        canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), "M4.75,5 V11.5 M11.75,7.5 C11.75,10 4.75,9 4.75,11.5"),
            Stroke = SettingsParts.Brush("Ag1SubtleForegroundBrush"),
            StrokeThickness = 1.2,
        });
        var tile = new Border { Style = SettingsParts.Style("Ag1SettingsTile"), Child = canvas, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(tile, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return tile;
    }

    private void Follow()
    {
        GitHubViewModel? wanted = _context?.Shell.Settings?.Page(static (calls, ui) => new GitHubViewModel(calls, ui));
        if (ReferenceEquals(wanted, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.PropertyChanged -= OnModelChanged;
        }

        _model = wanted;
        if (wanted is not null)
        {
            wanted.PropertyChanged += OnModelChanged;
        }

        Show();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(Show);

    private void Open()
    {
        _model?.Toggle();
        if (_model is { IsAdding: true })
        {
            _ = _token.Focus(FocusState.Programmatic);
        }
    }

    private void Show()
    {
        _body.Children.Clear();
        if (_model is not { } model)
        {
            return;
        }

        _readOnly.Text = model.ReadOnlyWords;
        _readOnly.Visibility = model.ReadOnlyWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (model.IsLoading)
        {
            _body.Children.Add(SettingsStates.Loading("Reading whether a token is kept…"));
            return;
        }

        if (model.IsFailed)
        {
            _body.Children.Add(SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None))));
            return;
        }

        _state.Text = model.StateLine;
        _add.Visibility = model.Present || model.IsAdding ? Visibility.Collapsed : Visibility.Visible;
        _replace.Visibility = _remove.Visibility = model.Present ? Visibility.Visible : Visibility.Collapsed;
        _add.IsEnabled = _replace.IsEnabled = _remove.IsEnabled = model.CanChange && !model.IsBusy;
        _replace.Content = model.IsAdding && model.Present ? "Close" : "Replace";
        _field.Visibility = model.IsAdding ? Visibility.Visible : Visibility.Collapsed;
        _save.IsEnabled = !model.IsBusy;
        _save.Content = model.IsBusy ? "Saving…" : "Save token";
        _row.Background = SettingsParts.Brush(model.IsAdding ? "Ag1ControlDisabledBrush" : "Ag1TransparentBrush");
        _note.Text = model.Note;
        _note.Visibility = model.HasNote ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_row, "GitHub, " + model.StateLine);
        _body.Children.Add(_frame);
    }

    /// <summary>Reads the token once, empties the box at once, and sends it.</summary>
    private void Send()
    {
        if (_model is not { } model || model.IsBusy)
        {
            return;
        }

        string token = _token.Password;
        _token.Password = string.Empty;
        Faults.Run(() => model.SaveAsync(token, CancellationToken.None));
    }
}
