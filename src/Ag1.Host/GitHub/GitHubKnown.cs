namespace Ag1.Host.GitHub;

/// <summary>
/// What the Host has learnt of the connected account while it talked to GitHub (2026-12-03), kept in memory and forgotten on disconnect:
/// where AG1 Sharp's app is installed and which repositories each installation covers, for the failure sentences; and which repositories
/// are private, for the guard after untrusted content. Nothing here is a secret.
/// </summary>
internal sealed class GitHubKnown(GitHubTokens tokens)
{
    private const int MaxRepositories = 20_000;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, bool> _private = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _defaults = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<GitHubInstallation>? _installations;
    private int _observed = tokens.Account;

    /// <summary>The app's installations when last read; null when not read, or not connected with the app.</summary>
    public IReadOnlyList<GitHubInstallation>? Installations
    {
        get
        {
            lock (_gate)
            {
                Reconcile();
                return _installations;
            }
        }
    }

    public void Installed(int account, IReadOnlyList<GitHubInstallation> installations)
    {
        lock (_gate)
        {
            Reconcile();
            tokens.RequireAccount(account);
            _installations = installations;
        }
    }

    /// <summary>Records whether <paramref name="repository"/> (<c>owner/name</c>) is private.</summary>
    public void Saw(int account, string repository, bool isPrivate)
    {
        lock (_gate)
        {
            Reconcile();
            tokens.RequireAccount(account);
            if (_private.Count < MaxRepositories || _private.ContainsKey(repository))
            {
                _private[repository] = isPrivate;
            }
        }
    }

    /// <summary>Records <paramref name="repository"/>'s default branch as GitHub named it (stage 2).</summary>
    public void SawDefault(int account, string repository, string branch)
    {
        lock (_gate)
        {
            Reconcile();
            tokens.RequireAccount(account);
            if (_defaults.Count < MaxRepositories || _defaults.ContainsKey(repository))
            {
                _defaults[repository] = branch;
            }
        }
    }

    /// <summary>The default branch of <paramref name="repository"/> as GitHub last named it; null when not known.</summary>
    public string? DefaultBranch(string repository)
    {
        lock (_gate)
        {
            Reconcile();
            return _defaults.GetValueOrDefault(repository);
        }
    }

    /// <summary>Whether <paramref name="repository"/> is private; null when not known.</summary>
    public bool? Private(string repository)
    {
        lock (_gate)
        {
            Reconcile();
            return _private.TryGetValue(repository, out bool value) ? value : null;
        }
    }

    // An old response can finish parsing after sign-in has changed. Check both
    // reads and writes inside the same lock that owns these dictionaries.
    private void Reconcile()
    {
        if (_observed != tokens.Account)
        {
            Clear();
        }
    }

    /// <summary>Forgets everything: the account changed.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _observed = tokens.Account;
            _private.Clear();
            _defaults.Clear();
            _installations = null;
        }
    }
}
