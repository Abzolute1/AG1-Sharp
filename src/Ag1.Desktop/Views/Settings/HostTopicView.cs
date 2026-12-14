using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// What the Host-backed topics of Models → Behaviour and Access share: their page model, made once per connection by the Settings host
/// and followed when the connection changes; the quiet note; a plain line where this window cannot change anything; the page's loading
/// and failed states in place of its content. A view builds its content in <see cref="Fill"/> and keeps its rows' own changes to
/// themselves; the page's note changes only the note, so a field being typed in is never rebuilt under the pointer.
/// </summary>
/// <typeparam name="T">The page model.</typeparam>
internal abstract class HostTopicView<T> : UserControl, ISettingsTopicView
    where T : SettingsPageModel
{
    private ShellContext? _context;
    private bool _pending;

    protected HostTopicView(string lead, string automationId)
    {
        Root.Children.Add(SettingsParts.Lead(lead));
        Root.Children.Add(Locked);
        Root.Children.Add(Note);
        Root.Children.Add(Body);
        Content = Root;
        AutomationProperties.SetAutomationId(Note, automationId + ".note");
        AutomationProperties.SetLiveSetting(Note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(Locked, automationId + ".locked");
    }

    /// <inheritdoc />
    public FrameworkElement View => this;

    /// <inheritdoc />
    public UIElement? TitleActions => null;

    /// <inheritdoc />
    public bool NeedsHost => true;

    /// <summary>The window's state; null until attached.</summary>
    protected ShellContext? Context => _context;

    /// <summary>The page model of this connection; null until the window is connected.</summary>
    protected T? Model { get; private set; }

    /// <summary>The lead, the lines and the content, in order.</summary>
    protected StackPanel Root { get; } = new();

    /// <summary>What the page shows under its lead and notes; <see cref="Fill"/> fills it.</summary>
    protected StackPanel Body { get; } = new();

    /// <summary>Why this window cannot change the page; collapsed when it can.</summary>
    protected TextBlock Locked { get; } = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    /// <summary>The quiet word after a change, or a refusal in plain words.</summary>
    protected TextBlock Note { get; } = new() { Style = SettingsParts.Style("Ag1TextInterface"), Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    /// <inheritdoc />
    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(ShellViewModel.Settings), StringComparison.Ordinal))
            {
                Follow();
            }
        };
        Follow();
    }

    /// <inheritdoc />
    public Task ShowAsync(string page)
    {
        Follow();
        return Model?.LoadAsync(CancellationToken.None) ?? Task.CompletedTask;
    }

    /// <inheritdoc />
    public virtual void Left() => Model?.ClearNote();

    /// <summary>Makes the page model for a connection.</summary>
    protected abstract T Make(ISettingsCalls calls, IUiDispatcher ui);

    /// <summary>Fills <see cref="Body"/> from <paramref name="model"/>, which is ready.</summary>
    protected abstract void Fill(T model);

    /// <summary>A property of the page model other than its state and note changed; the view rebuilds by default.</summary>
    protected virtual void OnChanged(T model, string? property) => Show();

    /// <summary>Shows the page as its model stands: loading, failed, or filled.</summary>
    protected void Show()
    {
        Body.Children.Clear();
        if (Model is not { } model)
        {
            return;
        }

        Locked.Text = LockedWords(model) ?? string.Empty;
        Locked.Visibility = Locked.Text.Length > 0 && model.IsReady ? Visibility.Visible : Visibility.Collapsed;
        ShowNote();
        if (model.IsLoading)
        {
            Body.Children.Add(Spaced(SettingsStates.Loading(LoadingWords)));
        }
        else if (model.IsFailed)
        {
            Body.Children.Add(Spaced(SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None)))));
        }
        else
        {
            Fill(model);
        }
    }

    /// <summary>A state in place of the page's groups, 24 px under the muted line as a group would be.</summary>
    private static FrameworkElement Spaced(FrameworkElement state)
    {
        state.Margin = new Thickness(0, 24, 0, 0);
        return state;
    }

    /// <summary>Rebuilds once the current work of the UI thread is done; many calls in a row rebuild once.</summary>
    protected void Later()
    {
        if (_pending)
        {
            return;
        }

        _pending = true;
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            _pending = false;
            Show();
        });
    }

    /// <summary>Follows what of <paramref name="model"/> the view shows besides its properties, such as its lists.</summary>
    protected virtual void Watch(T model)
    {
    }

    /// <summary>What the loading state says.</summary>
    protected abstract string LoadingWords { get; }

    /// <summary>Why this window cannot change the page; null when it can.</summary>
    protected virtual string? LockedWords(T model) => model.CanChange ? null : BehaviourWords.NotOwner;

    private void ShowNote()
    {
        Note.Text = Model?.Note ?? string.Empty;
        Note.Visibility = Note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Follow()
    {
        T? wanted = _context?.Shell.Settings?.Page<T>(Make);
        if (ReferenceEquals(wanted, Model))
        {
            return;
        }

        if (Model is { } old)
        {
            old.PropertyChanged -= OnModelChanged;
        }

        Model = wanted;
        if (wanted is not null)
        {
            wanted.PropertyChanged += OnModelChanged;
            Watch(wanted);
        }

        Show();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (Model is not { } model)
        {
            return;
        }

        switch (args.PropertyName)
        {
            case nameof(SettingsPageModel.Note) or nameof(SettingsPageModel.HasNote):
                ShowNote();
                break;
            case nameof(SettingsPageModel.State) or nameof(SettingsPageModel.Problem):
                Show();
                break;
            case nameof(SettingsPageModel.IsLoading) or nameof(SettingsPageModel.IsReady) or nameof(SettingsPageModel.IsEmpty) or nameof(SettingsPageModel.IsFailed):
                break;
            default:
                OnChanged(model, args.PropertyName);
                break;
        }
    });
}
