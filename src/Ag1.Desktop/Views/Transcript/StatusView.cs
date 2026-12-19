using System.Globalization;
using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// One live status with a spinner, a subtle <see cref="Shimmer"/> and elapsed time. The label changes in place.
/// Screen readers hear changes of meaning without a new announcement on every tick.
/// </summary>
internal sealed class StatusView : BlockView
{
    private readonly TextBlock _text = Ui.Text("Ag1TextUi", string.Empty, "Ag1MutedForegroundBrush");
    private readonly TextBlock _elapsed = Ui.Text("Ag1TextMeta");
    private readonly Shimmer _shimmer;
    private DispatcherQueueTimer? _clock;
    private DispatcherQueueTimer? _due;
    private string _heard = string.Empty;

    public StatusView()
    {
        _text.TextWrapping = TextWrapping.NoWrap;
        _text.TextTrimming = TextTrimming.CharacterEllipsis;
        _text.IsTextSelectionEnabled = false;
        _text.HorizontalAlignment = HorizontalAlignment.Left;
        _text.VerticalAlignment = VerticalAlignment.Center;
        _text.MaxWidth = 560;
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(_elapsed, FontNumeralAlignment.Tabular);
        _elapsed.VerticalAlignment = VerticalAlignment.Center;
        // The label alone can shrink. A long status must never cover the clock or draw over the next label.
        var words = new Grid { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_text);
        var line = new Grid { HorizontalAlignment = HorizontalAlignment.Left, ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(words, 1);
        SetColumn(_elapsed, 2);
        line.Children.Add(Ui.Spinner());
        line.Children.Add(words);
        line.Children.Add(_elapsed);
        Children.Add(line);
        _shimmer = new Shimmer(words, _text);

        AutomationProperties.SetAutomationId(this, StatusBlock.AutomationId);
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        Loaded += (_, _) =>
        {
            Motion.Changed += OnMotionChanged;
            Start();
        };
        Unloaded += (_, _) =>
        {
            Motion.Changed -= OnMotionChanged;
            Stop();
        };
    }

    private void OnMotionChanged(object? sender, EventArgs args) =>
        _shimmer.Want(Block is StatusBlock status && Shines(status));

    protected override void Show(TranscriptBlock block)
    {
        var status = (StatusBlock)block;
        _text.Text = status.Text;
        _heard = status.AutomationName;
        AutomationProperties.SetName(this, status.AutomationName);
        Elapsed(status);
        Start();
        _shimmer.Relit();
        Handed(status);
    }

    /// <summary>
    /// The time since <paramref name="since"/> as the running line writes it, <c>0:21</c>: the reasoning's header, which says it while it
    /// leads, writes it the same way, so the time goes on without a jump (row D-P8-117).
    /// </summary>
    internal static string Clock(DateTimeOffset since)
    {
        TimeSpan time = TimeProvider.System.GetUtcNow() - since;
        if (time < TimeSpan.Zero || since == default)
        {
            time = TimeSpan.Zero;
        }

        return time.TotalHours >= 1
            ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    protected override void Changed(TranscriptBlock block, string? property)
    {
        var status = (StatusBlock)block;
        switch (property)
        {
            case nameof(StatusBlock.Text):
                _text.Text = status.Text;
                _shimmer.Relit();
                break;
            case nameof(StatusBlock.AutomationName):
                Announce(status);
                break;
            case nameof(StatusBlock.Since):
                Elapsed(status);
                break;
            case nameof(StatusBlock.DueAt):
                Due(status);
                break;
            case nameof(StatusBlock.Source):
                _shimmer.Want(Shines(status));
                break;
            case nameof(StatusBlock.IsHanded):
                Handed(status);
                break;
            case null:
                Show(block);
                break;
        }
    }

    protected override void Release(TranscriptBlock block) => Stop();

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    /// <summary>Whether the band passes: while the turn works, not while it waits for the person's answer, nor while the line is silent.</summary>
    private static bool Shines(StatusBlock status) => status.Source is not LiveSource.Asking && !status.IsHanded;

    /// <summary>Tells a screen reader of a new meaning, never of a count.</summary>
    private void Announce(StatusBlock status)
    {
        AutomationProperties.SetName(this, status.AutomationName);
        if (!string.Equals(_heard, status.AutomationName, StringComparison.Ordinal))
        {
            _heard = status.AutomationName;
            FrameworkElementAutomationPeer.FromElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    /// <summary>The clock of the line, while it is on screen with a block: once a second, and the band while it is wanted.</summary>
    private void Start()
    {
        if (Block is not StatusBlock status || !IsLoaded)
        {
            return;
        }

        if (_clock is null)
        {
            _clock = DispatcherQueue.CreateTimer();
            _clock.Interval = TimeSpan.FromSeconds(1);
            _clock.IsRepeating = true;
            _clock.Tick += (_, _) => Second();
        }

        _clock.Start();
        _shimmer.Want(Shines(status));
        Due(status);
    }

    private void Stop()
    {
        _clock?.Stop();
        _due?.Stop();
        _shimmer.Stop();
    }

    private void Second()
    {
        if (Block is StatusBlock status)
        {
            status.Tick(TimeProvider.System.GetUtcNow());
            Elapsed(status);
        }
    }

    /// <summary>Asks again when the words that wait their turn are due.</summary>
    private void Due(StatusBlock status)
    {
        if (status.DueAt is not { } due || !IsLoaded)
        {
            _due?.Stop();
            return;
        }

        if (_due is null)
        {
            _due = DispatcherQueue.CreateTimer();
            _due.IsRepeating = false;
            _due.Tick += (_, _) => (Block as StatusBlock)?.Tick(TimeProvider.System.GetUtcNow());
        }

        TimeSpan wait = due - TimeProvider.System.GetUtcNow();
        _due.Interval = wait > TimeSpan.FromMilliseconds(1) ? wait : TimeSpan.FromMilliseconds(1);
        _due.Start();
    }

    private void Elapsed(StatusBlock status) => _elapsed.Text = Clock(status.Since);

    /// <summary>
    /// Silent while the reasoning's header says that the model thinks: the line takes no room, its band rests, and its clock still asks
    /// each second whether the model went quiet, which hands the words back.
    /// </summary>
    private void Handed(StatusBlock status)
    {
        Visibility = status.IsHanded ? Visibility.Collapsed : Visibility.Visible;
        _shimmer.Want(Shines(status));
    }
}
