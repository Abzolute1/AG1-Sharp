using System.Collections.Specialized;
using System.ComponentModel;
using Ag1.Desktop.Menus;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Ag1.Desktop.Views;

/// <summary>
/// The session panel's host (Session-v11): its sections are bound to the context; it draws the context's segmented bar from the
/// breakdown, opens the working-memory choice, opens and closes the Context breakdown and the Changes list, remembering both, and
/// opens a changed file's change in the transcript. Opening, closing, its width and whether it lies over the conversation are
/// <see cref="SessionPanel"/>'s.
/// </summary>
internal sealed partial class SessionPanelView : UserControl
{
    private PanelMemory _memory = PanelMemory.Load(file: null);
    private TaskViewModel? _task;
    private MenuSheet? _modes;

    public SessionPanelView()
    {
        InitializeComponent();
    }

    /// <summary>The window's shared state; null until the window attaches it.</summary>
    internal ShellContext? Context { get; private set; }

    /// <summary>Attaches the window's state and wires the panel's own actions.</summary>
    internal void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        _memory = PanelMemory.Load(PanelMemory.FileIn(SingleInstance.DataDirectory()));
        ContextToggle.Click += (_, _) =>
        {
            _memory.ContextOpen = !_memory.ContextOpen;
            ShowOpen();
        };
        ReviewChanges.Click += (_, _) =>
        {
            _memory.ChangesOpen = !_memory.ChangesOpen;
            ShowOpen();
            if (_memory.ChangesOpen)
            {
                // The old extent ends at Review on a short panel. Measure the expanded rows before
                // scrolling, and keep the heading in view even when the list exceeds the viewport.
                PanelScroll.UpdateLayout();
                double top = ChangesSection.TransformToVisual(PanelScroll).TransformPoint(default).Y;
                double height = Math.Min(ChangesSection.ActualHeight, PanelScroll.ViewportHeight);
                double delta = top < 0 ? top : Math.Max(0, top + height - PanelScroll.ViewportHeight);
                if (Math.Abs(delta) > 0.5)
                {
                    _ = PanelScroll.ChangeView(null, PanelScroll.VerticalOffset + delta, null, disableAnimation: !Motion.Enabled);
                }
            }
        };
        OutputsMore.Click += (_, _) => context.Shell.TaskPane?.Outputs.ToggleMore();
        OutputsList.ContextRequested += OnOutputMenu;
        MemoryButton.Click += (_, _) => Modes().Open();
        StoredButton.Click += (_, _) => context.Commands.OpenRecord("context");
        context.Shell.PropertyChanged += OnShell;
        Follow(context.Shell.TaskPane);
        ShowOpen();
        Bindings.Update();
    }

    /// <summary>A worker's stop in the session panel: at once, no question (C34).</summary>
    private void OnStopWork(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: Presentation.TaskPane.WorkRow row } && Context?.Shell.TaskPane is { } pane)
        {
            Faults.Run(() => pane.Work.StopAsync(row, CancellationToken.None));
        }
    }

    /// <summary>A changed file of the Review list: its latest change opens in its row of the transcript.</summary>
    private void OnOpenChange(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: string path })
        {
            Context?.Commands.RevealChange(path);
        }
    }

    private void OnFolder(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement anchor && Context?.Shell.SelectedSession?.WorkspacePath is { Length: > 0 } path)
        {
            OutputActions.Folder(path).ShowAt(anchor);
        }
    }

    private void OnOpenOutput(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: OutputRow row } && Context?.Shell.TaskPane?.Outputs is { } outputs)
        {
            Faults.Run(() => OutputActions.OpenAsync(row, outputs, XamlRoot, () => PreviewOpened(outputs)));
        }
    }

    private void PreviewOpened(OutputList outputs)
    {
        if (Context is { } context && ReferenceEquals(context.Shell.TaskPane?.Outputs, outputs))
        {
            context.Commands.CloseOverlays();
        }
    }

    private void OnOutputActions(object sender, RoutedEventArgs _)
    {
        if (sender is FrameworkElement { Tag: OutputRow row } anchor)
        {
            OutputMenu(row, anchor)?.ShowAt(anchor);
        }
    }

    private MenuFlyout? OutputMenu(OutputRow row, FrameworkElement anchor)
    {
        if (Context?.Shell.TaskPane?.Outputs is not { } outputs)
        {
            return null;
        }

        Action? review = null;
        if (row.Body.Path is { } path && ChangesList.ItemsSource is IEnumerable<Presentation.Conversation.ChangeRow> changes
            && changes.FirstOrDefault(change => string.Equals(change.Path.Replace('\\', '/'), path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)) is { } match)
        {
            review = () =>
            {
                if (ReferenceEquals(Context.Shell.TaskPane?.Outputs, outputs))
                {
                    Context.Commands.RevealChange(match.Path);
                }
            };
        }

        return OutputActions.Menu(row, outputs, anchor, Context.Shell.SelectedSession?.WorkspacePath, () => PreviewOpened(outputs), review);
    }

    /// <summary>Right click, Shift+F10 and the visible menu button offer the same actions.</summary>
    private void OnOutputMenu(UIElement _, ContextRequestedEventArgs args)
    {
        if (args.OriginalSource is not FrameworkElement source ||
            (source.Tag as OutputRow ?? source.DataContext as OutputRow) is not { } row ||
            OutputMenu(row, source) is not { } menu)
        {
            return;
        }

        if (args.TryGetPosition(source, out Windows.Foundation.Point point))
        {
            menu.ShowAt(source, point);
        }
        else
        {
            menu.ShowAt(source);
        }

        args.Handled = true;
    }

    private void OnShell(object? sender, PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(ShellViewModel.TaskPane), StringComparison.Ordinal) && Context is { } context)
        {
            Follow(context.Shell.TaskPane);
        }
    }

    /// <summary>Follows the session's context breakdown, so that its bar is drawn again as it changes.</summary>
    private void Follow(TaskViewModel? task)
    {
        if (_task is { } old)
        {
            old.Context.Kinds.CollectionChanged -= OnKinds;
        }

        _task = task;
        _modes = null;
        if (task is not null)
        {
            task.Context.Kinds.CollectionChanged += OnKinds;
        }

        Bar();
    }

    private void OnKinds(object? sender, NotifyCollectionChangedEventArgs args) => Bar();

    private void ShowOpen()
    {
        ContextDetail.Visibility = _memory.ContextOpen ? Visibility.Visible : Visibility.Collapsed;

        // One downward chevron, turned a quarter to point right while closed, over 167 ms (at once when Windows' animations are off).
        Motion.Rotate(ContextChevron, _memory.ContextOpen ? 0 : -90, new System.Numerics.Vector2(6, 6));
        ChangesList.Visibility = _memory.ChangesOpen ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(ContextToggle, _memory.ContextOpen ? "Hide the breakdown" : "Show the breakdown");
        string action = _memory.ChangesOpen ? "Hide changed files" : "Review changed files";
        ReviewChanges.Content = _memory.ChangesOpen ? "Hide" : "Review";
        ToolTipService.SetToolTip(ReviewChanges, action);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ReviewChanges, action);
    }

    /// <summary>
    /// The segmented bar (Session-v11): messages, tool results and tools in their swatches, the smaller kinds in one grey, then the free
    /// space and, at the end, what is kept for the answer; each as wide as its share of the window.
    /// </summary>
    private void Bar()
    {
        ContextBar.Children.Clear();
        ContextBar.ColumnDefinitions.Clear();
        if (_task?.Context.Kinds is not { Count: > 0 } kinds)
        {
            return;
        }

        IEnumerable<ContextKind> ordered = kinds.Where(static kind => kind.Swatch is not ContextKind.Free and not ContextKind.Reserved)
            .Concat(kinds.Where(static kind => string.Equals(kind.Swatch, ContextKind.Free, StringComparison.Ordinal)))
            .Concat(kinds.Where(static kind => string.Equals(kind.Swatch, ContextKind.Reserved, StringComparison.Ordinal)));
        foreach (ContextKind kind in ordered.Where(static kind => kind.Share > 0))
        {
            ContextBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(kind.Share, 0.004), GridUnitType.Star) });
            // Each segment in its legend swatch's own colour, free space included.
            var segment = new Border { Background = PanelBinds.Swatch(kind.Swatch) };
            Grid.SetColumn(segment, ContextBar.ColumnDefinitions.Count - 1);
            ContextBar.Children.Add(segment);
        }

        if (ContextBar.Children.Count > 0)
        {
            ((Border)ContextBar.Children[0]).CornerRadius = new CornerRadius(2, 0, 0, 2);
            var last = (Border)ContextBar.Children[^1];
            last.CornerRadius = ContextBar.Children.Count == 1 ? new CornerRadius(2) : new CornerRadius(0, 2, 2, 0);
        }
    }

    /// <summary>The working-memory choice: Auto with the Host's own reason, then Lean, Balanced and Roomy, each with its trade.</summary>
    private MenuSheet Modes() => _modes ??= new MenuSheet(MemoryButton, MemoryButton, FlyoutPlacementMode.LeftEdgeAlignedTop, MenuSheet.Wide, () =>
    {
        var page = new StackPanel();
        if (_task?.Context is { } context)
        {
            page.Children.Add(MenuRow.Heading("Working memory"));
            foreach (ContextModeChoice choice in context.Choices)
            {
                string trade = string.Equals(choice.Mode, "auto", StringComparison.Ordinal) && context.Reason.Length > 0 ? context.Reason : choice.Trade;
                MenuRow row = MenuRow.Described(choice.Label, trade, string.Equals(context.Mode, choice.Label, StringComparison.Ordinal), "details.context.memory." + choice.Mode, choice.Label + ". " + trade);
                row.Run = () => _modes?.Close(() => Faults.Run(() => context.ChooseAsync(choice, CancellationToken.None)));
                page.Children.Add(row);
            }

            page.Children.Add(MenuRow.Note("Applies from the next message. What is not in view stays stored and can be read back.", "details.context.memory.note"));
        }

        return page;
    });
}
