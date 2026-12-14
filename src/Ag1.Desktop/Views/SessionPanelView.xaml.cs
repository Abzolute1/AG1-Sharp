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
        GoalTracker.Attach(context);
        ReviewAccept.Click += (_, _) => Faults.Run(() => context.Shell.TaskPane?.Review.DecideAsync(accept: true, CancellationToken.None) ?? Task.CompletedTask);
        ReviewReturn.Click += (_, _) => Faults.Run(() => context.Shell.TaskPane?.Review.DecideAsync(accept: false, CancellationToken.None) ?? Task.CompletedTask);
        ContextToggle.Click += (_, _) =>
        {
            _memory.ContextOpen = !_memory.ContextOpen;
            ShowOpen();
        };
        ReviewChanges.Click += (_, _) =>
        {
            _memory.ChangesOpen = !_memory.ChangesOpen;
            ShowOpen();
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

    /// <summary>A row of the Outputs, clicked or chosen with Enter: what it names opens (row D-P8-118).</summary>
    private void OnOpenOutput(object _, ItemClickEventArgs args)
    {
        if (args.ClickedItem is OutputRow row && Context?.Shell.TaskPane?.Outputs is { } outputs)
        {
            Faults.Run(() => OutputActions.OpenAsync(row, outputs, XamlRoot));
        }
    }

    /// <summary>The menu of the Outputs row under the pointer, or of the row the keyboard is on (Shift+F10, the menu key).</summary>
    private void OnOutputMenu(UIElement _, ContextRequestedEventArgs args)
    {
        if (args.OriginalSource is not FrameworkElement source || Context?.Shell.TaskPane?.Outputs is not { } outputs)
        {
            return;
        }

        if ((source.DataContext as OutputRow ?? (source as ListViewItem)?.Content as OutputRow) is not { } row)
        {
            return;
        }

        FrameworkElement anchor = OutputsList.ContainerFromItem(row) as ListViewItem ?? source;
        MenuFlyout menu = OutputActions.Menu(row, outputs, anchor, Context.Shell.SelectedSession?.WorkspacePath);
        if (args.TryGetPosition(anchor, out Windows.Foundation.Point point))
        {
            menu.ShowAt(anchor, point);
        }
        else
        {
            menu.ShowAt(anchor);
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
        ToolTipService.SetToolTip(ReviewChanges, _memory.ChangesOpen ? "Hide the changed files" : "Show the changed files");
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
