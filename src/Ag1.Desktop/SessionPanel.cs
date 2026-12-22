using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// The session panel's behaviour (plan revisions 87 and 88, design notes C32 and C33): a short list of what
/// holds for the selected session, never tabs.
/// <list type="bullet">
///   <item>It opens from the top bar's toggle, the session's menu and Ctrl+D, and never by itself.</item>
///   <item>Its width follows the handle within <see cref="PanelSizes"/>. The width and whether it is open are kept with the
///   display preferences.</item>
///   <item>It lies beside the conversation, or over it when the window is narrow (C5's 1,100 px) or the conversation would
///   keep less than <see cref="MinConversation"/>.</item>
///   <item>Its overview and its list of changes are said again whenever what they show changes.</item>
/// </list>
/// </summary>
internal sealed class SessionPanel
{
    /// <summary>The narrowest the conversation is left beside the panel; below it the panel lies over the conversation.</summary>
    public const double MinConversation = 640;

    private readonly FrameworkElement _pane;
    private readonly Button _toggle;
    private readonly FrameworkElement _view;
    private readonly FrameworkElement _preview;
    private bool _restoreAfterPreview;
    private bool _manualOverPreview;
    private readonly FrameworkElement _changesSection;
    private readonly Action _journalWanted;
    private readonly DisplayPreferences _preferences;
    private readonly Func<double> _windowWidth;
    private ShellViewModel? _shell;
    private TaskViewModel? _task;
    private ConversationViewModel? _conversation;
    private Presentation.Pages.WorkspacesViewModel? _workspaces;
    private Presentation.Pages.ModelsViewModel? _models;
    private Presentation.Pages.ModeViewModel? _mode;
    private bool _narrow;
    private bool _cramped;
    private double _dragFrom;
    private double _dragTo;
    private double _width;
    private bool _dragging;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _clock;

    public SessionPanel(PanelParts parts, SessionOverview overview, DisplayPreferences preferences, Func<double> windowWidth, Action journalWanted)
    {
        ArgumentNullException.ThrowIfNull(parts);
        Overview = overview;
        _pane = parts.Pane;
        _toggle = parts.Toggle;
        _view = parts.View;
        _preview = parts.Preview;
        _changesSection = parts.ChangesSection;
        parts.ChangesList.ItemsSource = Changes;
        _preferences = preferences;
        _windowWidth = windowWidth;
        _journalWanted = journalWanted;
        _view.SizeChanged += (_, _) => Place();
        _preview.SizeChanged += (_, _) => Place();
        _preview.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Place());
        parts.Toggle.Click += (_, _) => Toggle(animate: true);
        parts.Grip.Started = () => _dragFrom = _dragTo = _pane.Width;
        parts.Grip.Dragged = moved => Drag(_dragFrom + moved);
        parts.Grip.Ended = EndDrag;
        parts.Grip.Reset = () => Keep(PanelSizes.Default);
        parts.Grip.Stepped = step => Keep(_pane.Width + step);
        _width = preferences.PanelWidth;
        _pane.Width = _width;

        // The running times of workers and background tasks move on once a second while the panel is open (C34).
        _clock = _pane.DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.Tick += (_, _) =>
        {
            if (IsOpen && _task?.Work is { AnyRunning: true } work)
            {
                work.Tick(TimeProvider.System.GetUtcNow());
            }
        };
        if (preferences.PanelOpen)
        {
            Open(animate: false);
        }
    }

    /// <summary>What the panel says of the session.</summary>
    public SessionOverview Overview { get; }

    /// <summary>The files the session changed, with their counts (C33).</summary>
    public ObservableCollection<ChangeRow> Changes { get; } = [];

    public bool IsOpen => _pane.Visibility == Visibility.Visible;

    /// <summary>Follows the shell, so that the panel says what the window holds now.</summary>
    public void Watch(ShellViewModel shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _shell = shell;
        shell.PropertyChanged += (_, args) =>
        {
            // Only a change of what the panel reads from asks it to follow again.
            if (args.PropertyName is nameof(ShellViewModel.TaskPane) or nameof(ShellViewModel.Conversation) or nameof(ShellViewModel.WorkspacesPage) or nameof(ShellViewModel.ModelsPage) or nameof(ShellViewModel.ModePage) or nameof(ShellViewModel.SelectedSession) or null)
            {
                Rewire();
            }
        };
        Rewire();
    }

    /// <summary>Opens or closes the panel; a keyboard action is never animated (C32).</summary>
    public void Toggle(bool animate)
    {
        _manualOverPreview = _preview.Visibility is Visibility.Visible;
        _restoreAfterPreview = false;
        if (IsOpen)
        {
            Close(animate);
        }
        else
        {
            Open(animate);
        }
    }

    /// <summary>Opens the panel; it slides in over 200 ms when <paramref name="animate"/> (v11).</summary>
    public void Open(bool animate)
    {
        bool wasOpen = IsOpen;
        _pane.Visibility = Visibility.Visible;
        AutomationProperties.SetName(_toggle, "Hide the session details");
        _toggle.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Ag1AccentBrush"];
        _preferences.PanelOpen = true;
        _clock.Start();
        Place();
        _journalWanted();
        if (animate && !wasOpen)
        {
            MotionMoves.SlideIn(_pane, 24, Motion.Panel);
        }
    }

    /// <summary>Closes the panel at once.</summary>
    public void Close() => Close(animate: false);

    /// <summary>Closes the panel; it slides out over 150 ms when <paramref name="animate"/> (v11).</summary>
    public void Close(bool animate) => Hide(animate, temporary: false);

    private void Hide(bool animate, bool temporary)
    {
        AutomationProperties.SetName(_toggle, "Show the session details");
        _toggle.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["Ag1TransparentBrush"];
        _restoreAfterPreview = temporary;
        if (!temporary)
        {
            _preferences.PanelOpen = false;
        }

        _clock.Stop();
        if (animate && IsOpen)
        {
            MotionMoves.SlideOut(_pane, 24, () =>
            {
                if (!_preferences.PanelOpen)
                {
                    _pane.Visibility = Visibility.Collapsed;
                }
            });
            return;
        }

        _pane.Visibility = Visibility.Collapsed;
    }

    /// <summary>Beside the conversation when the window is wide; over it, at its right, when it is narrow.</summary>
    public void Fold(bool narrow)
    {
        _narrow = narrow;
        Place();
    }

    /// <summary>Closes the panel when it lies over the conversation; true when it did.</summary>
    public bool CloseIfOver()
    {
        if (!(_narrow || _cramped) || !IsOpen)
        {
            return false;
        }

        Close();
        return true;
    }

    /// <summary>The handle moved: the panel follows it, never narrower than its minimum while the drag lasts.</summary>
    private void Drag(double requested)
    {
        _dragging = true;
        _dragTo = requested;
        _pane.Width = PanelSizes.Drag(requested, _windowWidth()) ?? PanelSizes.Minimum;
        Place();
    }

    /// <summary>The drag ended: kept, or closed when it ended below 150 px with the width it had before.</summary>
    private void EndDrag()
    {
        _dragging = false;
        if (PanelSizes.Drag(_dragTo, _windowWidth()) is null)
        {
            _pane.Width = _dragFrom;
            Close();
            return;
        }

        Keep(_pane.Width);
    }

    private void Keep(double width)
    {
        _width = PanelSizes.Shown(width, _windowWidth());
        _preferences.PanelWidth = _width;
        Place();
    }

    /// <summary>
    /// The width the user chose, held to what the window allows now; a window without a size yet (while it is being made)
    /// leaves it as chosen.
    /// </summary>
    private void Place()
    {
        double window = _windowWidth();
        if (window > 0 && !_dragging)
        {
            _pane.Width = PanelSizes.Shown(_width, window);
        }

        // A view not laid out yet has no width: it is not cramped. Taking it for cramped closed the panel the user had left open
        // whenever a session was chosen before the first layout (found by the session view's captures of 2026-12-03).
        bool preview = _preview.Visibility is Visibility.Visible;
        double occupied = preview ? _preview.ActualWidth : 0;
        _cramped = _view.ActualWidth > 0 && _view.ActualWidth - occupied - _pane.Width < MinConversation;
        if (!preview)
        {
            _manualOverPreview = false;
        }

        // Preview shares this grid. Preserve the saved choice while making room for the file
        // and composer, and let an explicit request to see details still open an overlay.
        if (preview && (_narrow || _cramped) && !_manualOverPreview)
        {
            if (IsOpen && _preferences.PanelOpen)
            {
                Hide(animate: false, temporary: true);
            }
        }
        else if (_restoreAfterPreview)
        {
            _restoreAfterPreview = false;
            Open(animate: false);
            return;
        }

        bool over = _narrow || _cramped;
        Grid.SetColumn(_pane, over ? 0 : 1);
        Grid.SetColumnSpan(_pane, over ? 2 : 1);

        // Over the conversation it stops above the composer, which it never covers (D6).
        Grid.SetRowSpan(_pane, over ? 1 : 2);
        _pane.HorizontalAlignment = over ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        Canvas.SetZIndex(_pane, over ? 1 : 0);
    }

    /// <summary>Follows whatever the panel reads from, when the shell has replaced it.</summary>
    private void Rewire()
    {
        if (_shell is not { } shell)
        {
            return;
        }

        if (!ReferenceEquals(_task, shell.TaskPane))
        {
            if (_task is { } old)
            {
                old.PropertyChanged -= OnChanged;
                old.Journal.Requests.CollectionChanged -= OnChanged;
            }

            _task = shell.TaskPane;
            if (_task is { } task)
            {
                task.PropertyChanged += OnChanged;
                task.Journal.Requests.CollectionChanged += OnChanged;
            }
        }

        if (!ReferenceEquals(_conversation, shell.Conversation))
        {
            if (_conversation is { } old)
            {
                old.Turns.CollectionChanged -= OnChanged;
            }

            _conversation = shell.Conversation;
            if (_conversation is { } conversation)
            {
                conversation.Turns.CollectionChanged += OnChanged;
            }
        }

        // Each source is followed while it is the shell's, and let go when the shell replaces it (D20).
        if (!ReferenceEquals(_workspaces, shell.WorkspacesPage) && shell.WorkspacesPage is { } workspaces)
        {
            if (_workspaces is { } old)
            {
                old.Workspaces.CollectionChanged -= OnChanged;
            }

            _workspaces = workspaces;
            workspaces.Workspaces.CollectionChanged += OnChanged;
        }

        if (!ReferenceEquals(_models, shell.ModelsPage) && shell.ModelsPage is { } models)
        {
            if (_models is { } old)
            {
                old.Profiles.CollectionChanged -= OnChanged;
            }

            _models = models;
            models.Profiles.CollectionChanged += OnChanged;
        }

        if (!ReferenceEquals(_mode, shell.ModePage) && shell.ModePage is { } mode)
        {
            if (_mode is { } old)
            {
                old.PropertyChanged -= OnChanged;
            }

            _mode = mode;
            mode.PropertyChanged += OnChanged;
        }

        Refresh();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args) => Refresh();

    private void OnChanged(object? sender, NotifyCollectionChangedEventArgs args) => Refresh();

    private void Refresh()
    {
        if (_shell is not { } shell)
        {
            return;
        }

        Overview.Show(
            shell.SelectedSession,
            _workspaces?.Workspaces ?? [],
            _models?.Profiles.FirstOrDefault(static card => card.InUse),
            _mode?.Mode ?? string.Empty,
            _task,
            _task?.Journal.Requests.LastOrDefault());
        Changes.Clear();
        foreach (ChangeRow change in ChangeTotals.Of(_conversation?.Turns ?? []))
        {
            Changes.Add(change);
        }

        Overview.ShowChanges(Changes);
        _changesSection.Visibility = Changes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
