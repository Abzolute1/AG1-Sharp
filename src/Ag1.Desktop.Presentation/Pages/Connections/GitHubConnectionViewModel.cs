using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.GitHub;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Settings → GitHub (the owner's brief of 2026-12-03), top to bottom: the account (one "Connect GitHub" by the best way this PC offers,
/// the one-time code copied and GitHub's page opened at once, polled at the Host's interval; who is connected, how, and until when;
/// what is left on GitHub after a disconnect), what models may do (the default, the two caps, each repository's level, kinds of write and
/// exceptions, all as the whole table <c>github.access.set</c> replaces), and the recent activity (<see cref="Activity"/>). Only the
/// owner's window changes anything; another sees the connection's state. No token crosses into this window.
/// </summary>
public sealed partial class GitHubConnectionViewModel : SettingsPageModel
{
    private readonly TimeProvider _time;
    private readonly GitHubSignIn _signIn;
    private readonly GitHubAccessQueue _access;
    private int _load;
    private readonly GitHubRepositoryQuery _repositories;
    private bool _check;

    public GitHubConnectionViewModel(ISettingsCalls calls, IUiDispatcher ui, TimeProvider? time = null)
        : base(calls, ui)
    {
        _time = time ?? TimeProvider.System;
        _repositories = new GitHubRepositoryQuery(calls, ui, Repositories, result => Page = result, words => Note = words);
        _access = new GitHubAccessQueue(calls, ui, table => Access = table, words => Note = words);
        _signIn = new GitHubSignIn(calls, ui, Follow, words => (Connecting, CodeCopied, Note) = (null, false, words));
        Activity = new GitHubActivityViewModel(calls, ui, _time, words => Ui.Post(() => Note = GitHubAccountWords.Clean(words, GitHubAccountWords.Refused)));
    }

    /// <summary>The Host confirmed it removed this account's credentials.</summary>
    public event EventHandler? Disconnected;

    /// <summary>The clipboard and the browser; the window sets them, a test records them.</summary>
    public IGitHubDesk? Desk { get; set; }

    /// <summary>The connection as the Host last stated it; null before it answered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected))]
    public partial GitHubStatusBody? Status { get; private set; }

    /// <summary>A connection being made; null when none is.</summary>
    [ObservableProperty]
    public partial GitHubConnectBody? Connecting { get; private set; }

    /// <summary>Whether the one-time code is on the clipboard.</summary>
    [ObservableProperty]
    public partial bool CodeCopied { get; private set; }

    /// <summary>The access table; null until read, and while not connected.</summary>
    [ObservableProperty]
    public partial GitHubAccessBody? Access { get; private set; }

    /// <summary>The last page of repositories read; null before one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoreWords), nameof(ShownWords))]
    public partial GitHubReposBody? Page { get; private set; }

    /// <summary>The models a repository's exception can name: each kind, then the owner's models.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<GitHubModelChoice> Models { get; private set; } = [GitHubModelChoice.OnThisPc, GitHubModelChoice.Cloud];

    /// <summary>The repositories shown, page after page.</summary>
    public ObservableCollection<GitHubRepoBody> Repositories { get; } = [];

    /// <summary>Recent activity.</summary>
    public GitHubActivityViewModel Activity { get; }

    /// <summary>The words searched for among the repositories.</summary>
    public string Query { get; private set; } = string.Empty;

    /// <summary>Whether GitHub is connected.</summary>
    public bool IsConnected => Status?.Connected == true;

    /// <summary>Whether AG1 Sharp's app is authorised but installed on no account, so it sees no repository.</summary>
    public bool NotInstalled => GitHubAccountWords.NotInstalled(Status);

    /// <summary>The way "Connect GitHub" takes; null when this PC offers neither AG1 Sharp's app nor the GitHub CLI.</summary>
    public string? PrimaryWay => GitHubAccountWords.PrimaryWay(Status);

    /// <summary>Why this window changes nothing here, in plain words; empty for the owner's.</summary>
    public string ReadOnlyWords => CanChange ? string.Empty : GitHubAccountWords.NotOwner;

    /// <summary>How often a waiting connection is asked about, as the Host's answer says, between 2 and 30 seconds.</summary>
    public TimeSpan PollEvery => TimeSpan.FromSeconds(Math.Clamp(Connecting?.IntervalSeconds ?? 5, 2, 30));

    /// <summary>"Renews by itself until 3 June 2027" or "Expires 3 June 2027"; empty when GitHub states neither.</summary>
    public string Term => Status is { } status ? GitHubAccountWords.Term(status, _time.LocalTimeZone) : string.Empty;

    /// <summary>"Show 30 more"; empty when every repository that matches is shown.</summary>
    public string MoreWords => GitHubTable.More(Page, Repositories.Count);

    /// <summary>"Showing 30 of 412 repositories."; empty before a page.</summary>
    public string ShownWords => GitHubTable.Shown(Page, Repositories.Count);

    /// <summary>What a repository's settings mean, in one quiet line; empty when no rule names it.</summary>
    public string SummaryOf(string repository) => Access is { } table && (GitHubTable.HasRule(table, repository) || repository.EndsWith("/*", StringComparison.Ordinal))
        ? string.Join(" ", GitHubTable.Summary(table, repository))
        : string.Empty;

    /// <summary>The model, or kind of model, a rule names.</summary>
    public GitHubModelChoice ChoiceOf(string model) => GitHubModelChoice.Of(Models, model);

    /// <summary>The models a new exception on <paramref name="repository"/> can name: those without one there yet.</summary>
    public IReadOnlyList<GitHubModelChoice> ChoicesFor(string repository) => Access is { } table
        ? [.. Models.Where(choice => GitHubTable.RuleOf(table, repository, choice.Rule) is null)]
        : [];

    /// <summary>Begins connecting by <paramref name="way"/>, the primary way when null; the code goes on the clipboard and GitHub opens at once.</summary>
    public async Task<bool> ConnectAsync(string? way, CancellationToken cancellationToken)
    {
        if (!CanChange || Connecting is not null || (way ?? PrimaryWay) is not { } chosen)
        {
            return false;
        }

        GitHubConnectBody? started = await _signIn.StartAsync(chosen, cancellationToken).ConfigureAwait(false);
        if (started is { State: "connected" })
        {
            await LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        return started is not null;
    }

    /// <summary>Asks where the connection being made stands; true while it still waits for the owner on GitHub.</summary>
    public async Task<bool> PollAsync(CancellationToken cancellationToken)
    {
        GitHubConnectBody? now = await _signIn.StepAsync(Connecting, cancel: false, cancellationToken).ConfigureAwait(false);
        if (string.Equals(now?.State, "connected", StringComparison.Ordinal))
        {
            await LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        return string.Equals(now?.State, "waiting", StringComparison.Ordinal);
    }

    /// <summary>Stops the connection being made.</summary>
    public Task CancelAsync(CancellationToken cancellationToken) => _signIn.StepAsync(Connecting, cancel: true, cancellationToken);

    /// <summary>Puts the code on the clipboard again.</summary>
    public void CopyAgain()
    {
        if (Connecting?.Code is { } code)
        {
            CodeCopied = Desk?.Copy(code) == true;
        }
    }

    /// <summary>Opens <paramref name="page"/> when it is one of GitHub's; false otherwise.</summary>
    public bool Open(string? page)
    {
        if (GitHubAccountWords.GitHubPage(page) is not { } address || Desk is not { } desk)
        {
            return false;
        }

        desk.Open(address);
        return true;
    }

    /// <summary>Removes AG1 Sharp's own copy of the sign-in; what is left on GitHub shows in its place.</summary>
    public async Task<bool> DisconnectAsync(CancellationToken cancellationToken)
    {
        if (!CanChange)
        {
            return false;
        }

        GitHubStatusBody? after = null;
        bool done = await SaveAsync(async () => after = await Calls.CallAsync<EmptyBody, GitHubStatusBody>(GitHubMethods.Disconnect, new EmptyBody(), cancellationToken).ConfigureAwait(false), "Disconnected. Your other apps stay signed in to GitHub.").ConfigureAwait(false);
        if (done)
        {
            Interlocked.Increment(ref _load);
            _signIn.Reset();
            InvalidateAccount();
            Ui.Post(() =>
            {
                if (after is { Connected: false })
                {
                    Disconnected?.Invoke(this, EventArgs.Empty);
                }

                (Status, Connecting, CodeCopied) = (after, null, false);
                ClearAccount();
            });
        }

        return done;
    }

    /// <summary>Asks GitHub again what the connection may reach (an app installed since), then reads the table and the repositories again.</summary>
    public Task CheckAsync(CancellationToken cancellationToken)
    {
        _check = true;
        return LoadAsync(cancellationToken);
    }

    /// <summary>Searches the repositories for <paramref name="query"/>, from the first page.</summary>
    public Task SearchAsync(string query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!CanChange || !IsConnected)
        {
            return Task.CompletedTask;
        }

        string next = query.Trim();
        if (!string.Equals(Query, next, StringComparison.Ordinal))
        {
            Query = next;
            Page = null;
            Repositories.Clear();
        }

        return _repositories.ReadAsync(Query, 1, cancellationToken);
    }

    /// <summary>The next page of repositories.</summary>
    public Task MoreAsync(CancellationToken cancellationToken) => CanChange && IsConnected && Page is { } page && page.Page < page.Pages ? _repositories.ReadAsync(Query, page.Page + 1, cancellationToken) : Task.CompletedTask;

    /// <summary>The level of every repository and every model without a rule of its own.</summary>
    public Task<bool> SetDefaultAsync(string level, CancellationToken cancellationToken) => SetAsync(table => GitHubTable.WithDefault(table, level), cancellationToken);

    /// <summary>A kind of write of the default.</summary>
    public Task<bool> SetDefaultClassAsync(GitHubActionClass actionClass, GitHubClassSetting setting, CancellationToken cancellationToken) =>
        SetAsync(table => GitHubTable.WithDefaultClass(table, actionClass, setting), cancellationToken);

    /// <summary>The most the models on this PC (<paramref name="local"/>) or the cloud models may do anywhere; <c>write</c> for no limit.</summary>
    public Task<bool> SetCapAsync(bool local, string level, CancellationToken cancellationToken) => SetAsync(table => GitHubTable.WithCap(table, local, level), cancellationToken);

    /// <summary>One of the owner's three switches (<see cref="GitHubTable.WithSwitch"/>).</summary>
    public Task<bool> SetSwitchAsync(string which, bool on, CancellationToken cancellationToken) => SetAsync(table => GitHubTable.WithSwitch(table, which, on), cancellationToken);

    /// <summary>A repository's level for <paramref name="model"/> (every model by default); null to follow the default, or to drop an exception.</summary>
    public Task<bool> SetRepositoryAsync(string repository, string? level, CancellationToken cancellationToken, string model = GitHubAccessRule.Any) =>
        SetAsync(table => GitHubTable.WithLevel(table, repository, level, model), cancellationToken);

    /// <summary>A kind of write on a repository for <paramref name="model"/> (every model by default).</summary>
    public Task<bool> SetClassAsync(string repository, GitHubActionClass actionClass, GitHubClassSetting setting, CancellationToken cancellationToken, string model = GitHubAccessRule.Any) =>
        SetAsync(table => GitHubTable.WithClass(table, repository, actionClass, setting, model), cancellationToken);

    /// <summary>A rule for every repository of an owner (<c>acme/*</c>) or for one by name; a pattern that names none is said and not sent.</summary>
    public Task<bool> AddPatternAsync(string pattern, string level, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        string named = pattern.Trim();
        if (GitHubTable.PatternProblem(named) is { } problem)
        {
            Note = problem;
            return Task.FromResult(false);
        }

        return SetRepositoryAsync(named, level, cancellationToken);
    }

    private void InvalidateAccount()
    {
        _repositories.Reset();
        _access.Reset();
    }

    private void ClearAccount()
    {
        (Access, Page, Query) = (null, null, string.Empty);
        Repositories.Clear();
        Activity.Reset();
        Models = [GitHubModelChoice.OnThisPc, GitHubModelChoice.Cloud];
    }

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind != EnvelopeKind.Event || !string.Equals(envelope.Method, GitHubMethods.Changed, StringComparison.Ordinal) || IsLoading)
        {
            return;
        }

        string? change = envelope.Body is null ? null : IpcBody.Decode<GitHubChangedBody>(envelope.Body).Change;
        _ = change switch
        {
            GitHubChanges.Access => CanChange && IsConnected ? _access.RefreshAsync(CancellationToken.None) : Task.CompletedTask,
            GitHubChanges.Activity => CanChange && IsConnected ? Activity.LoadAsync(CancellationToken.None) : Task.CompletedTask,
            GitHubChanges.Connecting => Task.CompletedTask,
            _ when Connecting is null => LoadAsync(CancellationToken.None),
            _ => Task.CompletedTask,
        };
    }

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        int load = Interlocked.Increment(ref _load);
        bool check = _check;
        _check = false;
        GitHubStatusBody status = await Calls.CallAsync<GitHubStatusRequestBody, GitHubStatusBody>(GitHubMethods.Status, new GitHubStatusRequestBody(check ? true : null), cancellationToken).ConfigureAwait(false);
        if (load != Volatile.Read(ref _load))
        {
            return false;
        }

        bool reset = !status.Connected || (Status is { Connected: true } previous && !string.Equals(previous.Login, status.Login, StringComparison.OrdinalIgnoreCase));
        if (reset)
        {
            InvalidateAccount();
        }

        Ui.Post(() =>
        {
            if (load == Volatile.Read(ref _load))
            {
                if (reset)
                {
                    ClearAccount();
                }

                Status = status;
            }
        });
        if (status.Connected && CanChange)
        {
            await _access.RefreshAsync(cancellationToken).ConfigureAwait(false);
            if (load == Volatile.Read(ref _load))
            {
                await _repositories.ReadAsync(Query, 1, cancellationToken, check).ConfigureAwait(false);
            }

            if (load == Volatile.Read(ref _load))
            {
                await ModelsAsync(load, cancellationToken).ConfigureAwait(false);
            }

            if (load == Volatile.Read(ref _load))
            {
                await Activity.LoadAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        return false;
    }

    private async Task ModelsAsync(int load, CancellationToken cancellationToken)
    {
        if (await GitHubModelChoice.ReadAsync(Calls, cancellationToken).ConfigureAwait(false) is { } models)
        {
            Ui.Post(() =>
            {
                if (load == Volatile.Read(ref _load))
                {
                    Models = models;
                }
            });
        }
    }

    private Task<bool> SetAsync(Func<GitHubAccessBody, GitHubAccessBody> change, CancellationToken cancellationToken) =>
        IsConnected ? _access.ChangeAsync(change, cancellationToken) : Task.FromResult(false);

    private void Follow(GitHubConnectBody flow, bool first)
    {
        if (string.Equals(flow.State, "waiting", StringComparison.Ordinal))
        {
            GitHubConnectBody? before = Connecting;
            GitHubConnectBody waiting = flow with { Code = flow.Code ?? before?.Code, Page = flow.Page ?? before?.Page };
            (Connecting, Note) = (waiting, string.Empty);
            if (first)
            {
                CodeCopied = waiting.Code is { } code && Desk?.Copy(code) == true;
                _ = Open(waiting.Page);
            }
        }
        else
        {
            (Connecting, CodeCopied, Note) = (null, false, GitHubAccountWords.Ended(flow));
        }

        if (flow.Status is { } status)
        {
            Status = status;
        }
    }
}
