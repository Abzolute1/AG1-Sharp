using System.Collections.Specialized;
using System.ComponentModel;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views;

/// <summary>
/// The live to-do list joined to the top of the composer's card (2026-12-10): it draws <see cref="TodoStrip"/> for the selected session,
/// whose rules decide what shows. The list is read again as the session's list changes, once for each change however many rows it brings,
/// and while a turn runs. It sits above the plan strip, whose top corners it then takes. It changes height at once, as the composer does
/// when its input grows, so that the conversation's own anchoring keeps the reader's place; only its arrival fades in and its chevron
/// turns. A screen reader hears the item in hand when it changes, never each update. It never takes the keyboard.
/// </summary>
internal sealed partial class TodoStripView : UserControl
{
    private static readonly CornerRadius CardTop = new(9, 9, 0, 0);
    private ShellContext? _context;
    private Border? _plan;
    private TaskViewModel? _task;
    private ConversationViewModel? _conversation;
    private bool _queued;
    private string _heard = string.Empty;

    public TodoStripView()
    {
        InitializeComponent();
    }

    /// <summary>What the list shows; null until the window attaches it.</summary>
    internal TodoStrip? Strip { get; private set; }

    /// <summary>Attaches the window's state; <paramref name="plan"/> is the plan strip under the list, whose top corners it takes while it shows.</summary>
    internal void Attach(ShellContext context, Border plan)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _plan = plan;
        TodoStrip strip = Strip = new TodoStrip(context.Preferences);
        List.ItemsSource = strip.Rows;
        Toggle.Click += (_, _) =>
        {
            strip.Toggle();
            ShowOpen();
        };
        strip.PropertyChanged += (_, _) => Draw();
        context.Shell.PropertyChanged += OnShell;
        Loaded += (_, _) => Fit();
        SizeChanged += (_, _) => Fit();
        Follow();
        ShowOpen();
    }

    private void OnShell(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ShellViewModel.TaskPane) or nameof(ShellViewModel.Conversation) or null)
        {
            Follow();
        }
    }

    /// <summary>Follows the selected session's list and its conversation; another session's list starts with its folds closed, unannounced.</summary>
    private void Follow()
    {
        if (_context is not { } context || Strip is not { } strip)
        {
            return;
        }

        if (!ReferenceEquals(_task, context.Shell.TaskPane))
        {
            if (_task is { } old)
            {
                old.Todos.CollectionChanged -= OnTodos;
            }

            _task = context.Shell.TaskPane;
            if (_task is { } task)
            {
                task.Todos.CollectionChanged += OnTodos;
            }

            strip.Clear();
            Refresh();
            _heard = strip.InHand;
        }

        if (!ReferenceEquals(_conversation, context.Shell.Conversation))
        {
            if (_conversation is { } old)
            {
                old.PropertyChanged -= OnConversation;
            }

            _conversation = context.Shell.Conversation;
            if (_conversation is { } conversation)
            {
                conversation.PropertyChanged += OnConversation;
            }

            Refresh();
        }
    }

    private void OnConversation(object? sender, PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(ConversationViewModel.IsRunning), StringComparison.Ordinal))
        {
            Queue();
        }
    }

    /// <summary>The Host's list is put in place one row at a time; it is read once they are all there.</summary>
    private void OnTodos(object? sender, NotifyCollectionChangedEventArgs args) => Queue();

    private void Queue()
    {
        if (!_queued)
        {
            _queued = DispatcherQueue.TryEnqueue(() =>
            {
                _queued = false;
                Refresh();
            });
        }
    }

    private void Refresh() => Strip?.Show(_task?.Todos ?? [], _conversation?.IsRunning ?? false);

    /// <summary>Draws what the list says now; it fades in when it arrives and leaves at once.</summary>
    private void Draw()
    {
        if (Strip is not { } strip)
        {
            return;
        }

        ProgressText.Text = strip.Progress;
        ClosedText.Text = strip.Line;
        ClosedMark.Visibility = strip.InHand.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ClosedText.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[strip.InHand.Length > 0 ? "Ag1ForegroundBrush" : "Ag1MutedForegroundBrush"];
        AutomationProperties.SetName(Bar, strip.AccessibleName);
        Visibility shown = strip.IsShown ? Visibility.Visible : Visibility.Collapsed;
        if (Visibility != shown)
        {
            Visibility = shown;
            if (_plan is { } plan)
            {
                plan.CornerRadius = strip.IsShown ? default : CardTop;
            }

            if (strip.IsShown)
            {
                Motion.FadeIn(Bar);
            }
        }

        Announce(strip);
    }

    /// <summary>The list open or closed: its rows, the closed line, the chevron down while open and up while closed, and its words.</summary>
    private void ShowOpen()
    {
        if (Strip is not { } strip)
        {
            return;
        }

        ListScroll.Visibility = strip.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        ClosedLine.Visibility = strip.IsOpen ? Visibility.Collapsed : Visibility.Visible;
        Motion.Rotate(Chevron, strip.IsOpen ? 0 : 180, new System.Numerics.Vector2(6, 6));
        AutomationProperties.SetName(Toggle, strip.ToggleName);
        ToolTipService.SetToolTip(Toggle, strip.IsOpen ? "Hide the items" : "Show the items");
        if (strip.IsOpen)
        {
            Motion.FadeIn(ListScroll);
        }
    }

    /// <summary>Tells a screen reader, politely, of a new item in hand while the list shows; never of a count or of another row.</summary>
    private void Announce(TodoStrip strip)
    {
        if (strip.InHand.Length == 0 || string.Equals(strip.InHand, _heard, StringComparison.Ordinal))
        {
            return;
        }

        _heard = strip.InHand;
        if (strip.IsShown)
        {
            string words = "Now: " + strip.InHand;
            Announcer.Text = words;
            AutomationProperties.SetName(Announcer, words);
            FrameworkElementAutomationPeer.FromElement(Announcer)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>The rows scroll past a quarter of the window, between three rows and 216 px.</summary>
    private void Fit()
    {
        if (XamlRoot is { } root)
        {
            ListScroll.MaxHeight = TodoFolding.ListHeight(root.Size.Height);
        }
    }

    /// <summary>
    /// A fold's click: it opens or closes, and the keyboard stays on it, since its row is drawn again with its new words. Only a fold the
    /// keyboard was on gets it back.
    /// </summary>
    private void OnFold(object sender, RoutedEventArgs _)
    {
        if (sender is not Button { Tag: TodoRow row } button || Strip is not { } strip)
        {
            return;
        }

        FocusState had = button.FocusState;
        strip.ToggleFold(row.Kind);
        if (had is FocusState.Keyboard or FocusState.Programmatic)
        {
            FocusFoldLater(strip, row.Kind);
        }
    }

    /// <summary>Gives the keyboard back to the fold <paramref name="kind"/> once its new row is drawn.</summary>
    private void FocusFoldLater(TodoStrip strip, string kind) => _ = DispatcherQueue.TryEnqueue(() =>
    {
        int index = strip.Rows.ToList().FindIndex(shown => string.Equals(shown.Kind, kind, StringComparison.Ordinal));
        if (index >= 0 && List.ContainerFromIndex(index) is DependencyObject container && Find<Button>(container) is { } again)
        {
            again.Focus(FocusState.Keyboard);
        }
    });

    private static T? Find<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (int index = 0; index < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, index);
            if ((child as T ?? Find<T>(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
