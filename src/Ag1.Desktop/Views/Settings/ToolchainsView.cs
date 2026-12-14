using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Folders and tools → Toolchains: what the Host found on this PC and what it allows, in one thin frame: each its name, a quiet line ("Allowed"
/// with its folder, its folder, or, plainly with the outline mark, why it cannot be allowed as it is), and Allow or Remove. Loading,
/// empty, failed and offline each have their designed state; a window that is not the owner's says why it changes nothing.
/// </summary>
internal sealed class ToolchainsView : UserControl, ISettingsTopicView
{
    private readonly StackPanel _page = new();
    private readonly TextBlock _readOnly = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1TextInterface"), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _list = new();
    private ShellContext? _context;
    private ToolchainsViewModel? _model;

    public ToolchainsView()
    {
        _page.Children.Add(SettingsParts.Lead(ToolchainsViewModel.Lead));
        _page.Children.Add(_readOnly);
        _page.Children.Add(_note);
        _page.Children.Add(SettingsParts.Heading("Toolchains", first: true));
        _page.Children.Add(_list);
        _page.Children.Add(SettingsParts.Foot("Allowed toolchains can be read and run by every contained process, never changed."));
        Content = _page;
        AutomationProperties.SetAutomationId(_note, "toolchains.note");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
    }

    public FrameworkElement View => this;

    /// <summary>The icon of its empty state: a chip.</summary>
    public const string Icon = "M3,3 H13 V13 H3 Z M6,6 H10 V10 H6 Z";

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

    public void Left() => _model?.ClearNote();

    private void Follow()
    {
        ToolchainsViewModel? wanted = _context?.Shell.Settings?.Page(static (calls, ui) => new ToolchainsViewModel(calls, ui));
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
            wanted.Rows.CollectionChanged += (_, _) => DispatcherQueue.TryEnqueue(ShowList);
        }

        ShowWords();
        ShowList();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (args.PropertyName is nameof(ToolchainsViewModel.State))
        {
            ShowList();
        }

        ShowWords();
    });

    private void ShowWords()
    {
        if (_model is not { } model)
        {
            return;
        }

        _readOnly.Text = model.ReadOnlyWords;
        _readOnly.Visibility = model.ReadOnlyWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _note.Text = model.Note;
        _note.Visibility = model.HasNote ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowList()
    {
        _list.Children.Clear();
        if (_model is not { } model)
        {
            return;
        }

        if (model.IsLoading)
        {
            _list.Children.Add(SettingsStates.Loading("Looking for toolchains on this PC…"));
        }
        else if (model.IsFailed)
        {
            _list.Children.Add(SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None))));
        }
        else if (model.Rows.Count == 0)
        {
            _list.Children.Add(SettingsStates.Empty(
                "None found",
                "No .NET SDK, Node.js, Python, Git or package cache was found in its usual place. Commands can still use what is inside your folders.",
                "toolchains.empty",
                ToolchainsView.Icon));
        }
        else
        {
            Border frame = SettingsParts.Frame(model.Rows.Select(row => (UIElement)Row(row, model)));
            AutomationProperties.SetAutomationId(frame, "toolchains.list");
            AutomationProperties.SetName(frame, "Toolchains on this PC");
            _list.Children.Add(frame);
        }
    }

    private static Grid Row(ToolchainRow row, ToolchainsViewModel model)
    {
        var line = new Grid { MinHeight = 60, Padding = new Thickness(16, 8, 16, 8), ColumnSpacing = 12 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = row.Title, Style = SettingsParts.Style("Ag1SettingsName") });
        var state = new StateLine(new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap });
        SettingsParts.Dotted(state.Words, row.Granted ? ["Allowed", row.Path] : [row.Detail]);
        state.Show(row.Refusal is null ? StateTone.None : StateTone.Problem);
        words.Children.Add(state);
        line.Children.Add(words);
        AutomationProperties.SetName(line, row.AccessibleName);
        if (row.HasAction)
        {
            var action = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = row.Action, IsEnabled = row.CanChange, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetAutomationId(action, row.ActionId);
            AutomationProperties.SetName(action, row.ActionName);
            action.Click += (_, _) =>
            {
                action.IsEnabled = false;
                Faults.Run(() => model.ToggleAsync(row, CancellationToken.None));
            };
            Grid.SetColumn(action, 1);
            line.Children.Add(action);
        }

        return line;
    }
}
