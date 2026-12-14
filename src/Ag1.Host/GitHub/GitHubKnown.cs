namespace Ag1.Host.GitHub;

/// <summary>
/// What the Host has learnt of the connected account while it talked to GitHub (2026-12-03), kept in memory and forgotten on disconnect:
/// where AG1 Sharp's app is installed and which repositories each installation covers, for the failure sentences; and which repositories
/// are private, for the guard after untrusted content. Nothing here is a secret.
/// </summary>
internal sealed class GitHubKnown
{
    private const int MaxRepositories = 20_000;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, bool> _private = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _defaults = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<GitHubInstallation>? _installations;

    /// <summary>The app's installations when last read; null when not read, or not connected with the app.</summary>
    public IReadOnlyList<GitHubInstallation>? Installations
    {
        get
        {
            lock (_gate)
            {
                return _installations;
            }
        }

        set
        {
            lock (_gate)
            {
                _installations = value;
            }
        }
    }

    /// <summary>Records whether <paramref name="repository"/> (<c>owner/name</c>) is private.</summary>
    public void Saw(string repository, bool isPrivate)
    {
        lock (_gate)
        {
            if (_private.Count < MaxRepositories || _private.ContainsKey(repository))
            {
                _private[repository] = isPrivate;
            }
        }
    }

    /// <summary>Records <paramref name="repository"/>'s default branch as GitHub named it (stage 2).</summary>
    public void SawDefault(string repository, string branch)
    {
        lock (_gate)
        {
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
            return _defaults.GetValueOrDefault(repository);
        }
    }

    /// <summary>Whether <paramref name="repository"/> is private; null when not known.</summary>
    public bool? Private(string repository)
    {
        lock (_gate)
        {
            return _private.TryGetValue(repository, out bool value) ? value : null;
        }
    }

    /// <summary>Forgets everything: the account changed.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _private.Clear();
            _defaults.Clear();
            _installations = null;
        }
    }
}
