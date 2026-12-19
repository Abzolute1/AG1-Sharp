using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Settings → GitHub (the owner's brief of 2026-12-03), top to bottom: the account (<see cref="GitHubAccountPart"/>), what models may do
/// (<see cref="GitHubAccessParts"/> and <see cref="GitHubRepositoriesPart"/>) and the recent activity (<see cref="GitHubActivityPart"/>),
/// the last three only for the owner's window once GitHub is connected. Each part is redrawn only when what it shows changed, so an open
/// fold stays open. While a code waits, the connection is asked about at the Host's interval; the pasted token is the quiet last way
/// (<see cref="GitHubView"/>), and keeping one reads the connection again. While AG1 Sharp's app is installed on no account, coming
/// back to the window (focus returning to the page, or the pointer entering it, at most every few seconds) asks GitHub again, so an
/// install finished in the browser shows without a click.
/// </summary>
internal sealed class GitHubConnectionView : UserControl, ISettingsTopicView
{
    private static readonly TimeSpan RecheckEvery = TimeSpan.FromSeconds(5);
    private readonly StackPanel _page = new();
    private readonly TextBlock _readOnly = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 12, 8, 0), Visibility = Visibility.Collapsed };
    private readonly ContentPresenter _account = new();
    private readonly GitHubAccessParts _access = new();
    private readonly GitHubRepositoriesPart _repositories = new();
    private readonly GitHubActivityPart _activity = new();
    private readonly GitHubView _token = new("A token you made on GitHub");
    private readonly GitHubDesk _desk = new();
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _poll;
    private ShellContext? _context;
    private GitHubConnectionViewModel? _model;
    private GitHubViewModel? _tokenModel;
    private bool _accountPending;
    private long _checked;

    public GitHubConnectionView()
    {
        _page.Children.Add(SettingsParts.Lead("Connect once, then choose what models may do in each repository, and which models may do it."));
        _page.Children.Add(_readOnly);
        _page.Children.Add(_note);
        _page.Children.Add(_account);
        _page.Children.Add(_access);
        _page.Children.Add(_repositories);
        _page.Children.Add(_activity);
        _token.Loaded += (_, _) => Lead(_token);
        AutomationProperties.SetAutomationId(_note, "github.note");
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Content = _page;
        GotFocus += (_, _) => Returned();
        PointerEntered += (_, _) => Returned();
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => null;

    public bool NeedsHost => true;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _token.Attach(context);
        context.Shell.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Presentation.Shell.ShellViewModel.Settings), StringComparison.Ordinal))
            {
                Follow();
            }
        };
        Follow();
    }

    public async Task ShowAsync(string page)
    {
        Follow();
        await _token.ShowAsync(page).ConfigureAwait(true);
        if (_model is { } model)
        {
            await model.LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    public void Left()
    {
        _token.Left();
        _model?.ClearNote();
    }

    private void Follow()
    {
        GitHubViewModel? token = _context?.Shell.Settings?.Page(static (calls, ui) => new GitHubViewModel(calls, ui));
        if (!ReferenceEquals(token, _tokenModel))
        {
            if (_tokenModel is { } oldToken)
            {
                oldToken.TokenChanged -= OnToken;
            }

            _tokenModel = token;
            if (token is not null)
            {
                token.TokenChanged += OnToken;
            }
        }

        GitHubConnectionViewModel? wanted = _context?.Shell.Settings?.Page(static (calls, ui) => new GitHubConnectionViewModel(calls, ui));
        if (ReferenceEquals(wanted, _model))
        {
            return;
        }

        if (_model is { } old)
        {
            old.PropertyChanged -= OnChanged;
            old.Disconnected -= OnDisconnected;
        }

        _model = wanted;
        if (wanted is not null)
        {
            wanted.Desk = _desk;
            wanted.PropertyChanged += OnChanged;
            wanted.Disconnected += OnDisconnected;
        }

        _repositories.Follow(wanted);
        _activity.Follow(wanted);
        Account();
        Table();
    }

    /// <summary>A token kept or removed changes how GitHub is connected: the connection is read again.</summary>
    private void OnToken(object? sender, EventArgs args)
    {
        if (_model is { } model)
        {
            Faults.Run(() => model.LoadAsync(CancellationToken.None));
        }
    }

    private void OnDisconnected(object? sender, EventArgs args)
    {
        _token.Left();
        _tokenModel?.Disconnected();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        switch (args.PropertyName)
        {
            case nameof(GitHubConnectionViewModel.Note):
                _note.Text = _model?.Note ?? string.Empty;
                _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                break;
            case nameof(GitHubConnectionViewModel.Access):
            case nameof(GitHubConnectionViewModel.Models):
                Table();
                break;
            case nameof(GitHubConnectionViewModel.Page):
                _repositories.Paged();
                break;
            case nameof(GitHubConnectionViewModel.Status):
            case nameof(GitHubConnectionViewModel.State):
                Account();
                Table();
                break;
            case nameof(GitHubConnectionViewModel.Connecting):
            case nameof(GitHubConnectionViewModel.CodeCopied):
            case nameof(GitHubConnectionViewModel.Problem):
                Account();
                break;
        }
    });

    /// <summary>Redraws the account once for any number of changes that arrive together.</summary>
    private void Account()
    {
        if (_accountPending)
        {
            return;
        }

        _accountPending = true;
        _ = DispatcherQueue.TryEnqueue(() =>
        {
            _accountPending = false;
            ShowAccount();
        });
    }

    private void ShowAccount()
    {
        if (_model is not { } model)
        {
            _account.Content = null;
            return;
        }

        _readOnly.Text = model.ReadOnlyWords;
        _readOnly.Visibility = model.ReadOnlyWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (model.IsLoading || model.IsFailed)
        {
            FrameworkElement state = model.IsLoading ? SettingsStates.Loading("Reading the GitHub connection…") : SettingsStates.Failed(model.Problem, () => Faults.Run(() => model.LoadAsync(CancellationToken.None)));
            state.Margin = new Thickness(0, 24, 0, 0);
            _account.Content = state;
        }
        else
        {
            _account.Content = GitHubAccountPart.Build(model, _token);
        }

        Polling(model);
    }

    /// <summary>What models may do and the recent activity: shown for the owner's window once GitHub is connected and the table was read.</summary>
    private void Table()
    {
        bool shown = _model is { IsConnected: true, Access: not null, IsReady: true };
        _access.Visibility = _repositories.Visibility = _activity.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (shown && _model is { } model)
        {
            _access.Show(model);
            _repositories.Refresh();
        }
    }

    /// <summary>Asks where a waiting connection stands at the Host's interval, and stops when it no longer waits.</summary>
    private void Polling(GitHubConnectionViewModel model)
    {
        if (model.Connecting is null)
        {
            _poll?.Stop();
            return;
        }

        if (_poll is null)
        {
            _poll = DispatcherQueue.CreateTimer();
            _poll.IsRepeating = true;
            _poll.Tick += OnPoll;
        }

        _poll.Interval = model.PollEvery;
        if (!_poll.IsRunning)
        {
            _poll.Start();
        }
    }

    /// <summary>The person came back to the page while the app is installed on no account: GitHub is asked again, at most every few seconds.</summary>
    private void Returned()
    {
        if (_model is not { NotInstalled: true, IsReady: true } model || (_checked != 0 && TimeProvider.System.GetElapsedTime(_checked) < RecheckEvery))
        {
            return;
        }

        _checked = TimeProvider.System.GetTimestamp();
        Faults.Run(() => model.CheckAsync(CancellationToken.None));
    }

    private void OnPoll(Microsoft.UI.Dispatching.DispatcherQueueTimer timer, object args) =>
        Faults.Run(() => _model?.PollAsync(CancellationToken.None) ?? Task.CompletedTask);

    /// <summary>The token view's own muted line is left out: the page has one.</summary>
    private static void Lead(FrameworkElement view)
    {
        if (view is UserControl { Content: StackPanel { Children: [TextBlock first, ..] } } && ReferenceEquals(first.Style, SettingsParts.Style("Ag1SettingsLead")))
        {
            first.Visibility = Visibility.Collapsed;
        }
    }
}
