using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.LocalModels.Settings;
using Ag1.Host.Providers.Catalog;

namespace Ag1.Host.Providers;

/// <summary>
/// The providers the Host can reach (provider setup of 2026-12-03): the shipped catalog, which keys the vault holds, what each
/// provider's list said for its key, and the model servers found on this PC. It answers from memory at once (<see cref="Snapshot"/>),
/// and is brought up to date when asked (<see cref="RefreshAsync"/>): the vault is read again at most every <see cref="KeysFor"/>, this
/// PC looked at again at most every <see cref="FoundFor"/>, and a provider's list read again in the background at most daily.
/// </summary>
internal sealed class ProviderDirectory : IAsyncDisposable
{
    /// <summary>How long what the vault said is kept.</summary>
    public static readonly TimeSpan KeysFor = TimeSpan.FromSeconds(10);

    /// <summary>How long the servers found are kept before this PC is looked at again.</summary>
    public static readonly TimeSpan FoundFor = TimeSpan.FromSeconds(30);

    /// <summary>How old a provider's list may be before it is read again in the background.</summary>
    public static readonly TimeSpan ListFor = TimeSpan.FromDays(1);

    private readonly Lock _gate = new();
    private readonly ISecretStore _secrets;
    private readonly LocalDetector? _detector;
    private readonly IReadOnlyList<ProviderProfile> _builtIn;
    private readonly bool _readLists;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _background = [];
    private readonly HashSet<string> _listing = new(StringComparer.Ordinal);
    private Dictionary<string, SecretStatus> _keys = new(StringComparer.Ordinal);
    private IReadOnlyList<FoundServer> _found = [];
    private DateTimeOffset _keysAt = DateTimeOffset.MinValue;
    private long _keysChanged;
    private DateTimeOffset _foundAt = DateTimeOffset.MinValue;
    private DirectorySnapshot? _snapshot;

    /// <summary>
    /// A directory over these; with no <paramref name="detector"/> nothing on this PC is looked for, and without <paramref name="readLists"/>
    /// a provider's list is read only when it is checked, never in the background (a test's Host, whose fixtures count their requests).
    /// </summary>
    public ProviderDirectory(ShippedCatalog catalog, ProviderStateStore store, ISecretStore secrets, IEgressClient egress, TimeProvider time, LocalDetector? detector, IReadOnlyList<ProviderProfile> builtIn, bool readLists = true)
    {
        _readLists = readLists;
        Catalog = catalog;
        Store = store;
        _secrets = secrets;
        Egress = egress;
        Time = time;
        _detector = detector;
        _builtIn = builtIn;
    }

    /// <summary>The shipped catalog.</summary>
    internal SemaphoreSlim Changes { get; } = new(1, 1);

    public ShippedCatalog Catalog { get; }

    /// <summary>The Host's record of each provider.</summary>
    public ProviderStateStore Store { get; }

    /// <summary>The egress its checks go through.</summary>
    public IEgressClient Egress { get; }

    /// <summary>Its clock.</summary>
    public TimeProvider Time { get; }

    /// <summary>The vault its egress reads, where a key being checked is staged; null when keys cannot be set through it.</summary>
    public StagingVault? Staging { get; init; }

    /// <summary>
    /// The sampling a request with no reasoning carries for the model in the file a server names, when the Host knows that model's family
    /// (the library's models, D-P8-94); null, or a null answer, leaves requests without sampling. Asked when this PC is looked at.
    /// </summary>
    public Func<string, WireSampling?>? OffSamplingOf { get; set; }

    /// <summary>
    /// Whether the model in the file a server names wants answers longer than the usual ceiling (a local Qwen 4, row D-P8-105); null, or
    /// false, leaves its output limit as before. Asked when this PC is looked at.
    /// </summary>
    public Func<string, bool>? LongAnswersOf { get; set; }

    /// <summary>The directory as it stands, from memory.</summary>
    public DirectorySnapshot Snapshot()
    {
        lock (_gate)
        {
            return _snapshot ??= DirectoryBuilder.Build(Catalog, Store, _keys, _found, _builtIn);
        }
    }

    /// <summary>Whether the vault held a key named <paramref name="name"/> when it was last read.</summary>
    public bool HasKey(string name)
    {
        lock (_gate)
        {
            return _keys.TryGetValue(name, out SecretStatus? status) && status.Present;
        }
    }

    /// <summary>
    /// Brings the directory up to date: the vault's keys (for the catalog's providers and <paramref name="names"/>) and this PC's servers
    /// when they are older than they may be, or with <paramref name="force"/>; then a provider's list read again in the background when
    /// it is older than a day. A failure leaves what was known.
    /// </summary>
    public async Task RefreshAsync(IEnumerable<string> names, bool force, CancellationToken cancellationToken)
    {
        DateTimeOffset now = Time.GetUtcNow();
        bool keys, look;
        lock (_gate)
        {
            keys = force || now - _keysAt >= KeysFor;
            look = _detector is not null && (force || now - _foundAt >= FoundFor);
        }

        Task readKeys = keys ? ReadKeysAsync(names, cancellationToken) : Task.CompletedTask;
        Task find = look ? FindAsync(cancellationToken) : Task.CompletedTask;
        await Task.WhenAll(readKeys, find).ConfigureAwait(false);
        RefreshListsInBackground();
    }

    /// <summary>Starts a refresh in the background, as the Host does when it starts and before a turn; it never waits.</summary>
    public void RefreshInBackground(IEnumerable<string> names)
    {
        List<string> named = [.. names];
        Track(Task.Run(() => RefreshAsync(named, force: false, _stop.Token), _stop.Token));
    }

    /// <summary>Forgets what the vault said, so that the next refresh reads it again.</summary>
    public void KeysChanged()
    {
        lock (_gate)
        {
            _keysAt = DateTimeOffset.MinValue;
            _keysChanged++;
            _snapshot = null;
        }
    }

    /// <summary>Forgets the snapshot, after the record changed.</summary>
    public void Changed()
    {
        lock (_gate)
        {
            _snapshot = null;
        }
    }

    /// <summary>Records that a real turn completed with the provider <paramref name="profile"/> reaches, the first time it does.</summary>
    public void MarkTested(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string? provider = Snapshot().Find(profile)?.Facts.ProviderId
            ?? Catalog.Files.FirstOrDefault(file => file.Provider.BaseUrl is { } url && string.Equals(new Uri(url).GetLeftPart(UriPartial.Authority), profile.Origin, StringComparison.Ordinal))?.Provider.Id;
        if (provider is null || Store.Get(provider).TestedAt is not null)
        {
            return;
        }

        DateTimeOffset now = Time.GetUtcNow();
        try
        {
            Store.Update(provider, record => record with { TestedAt = record.TestedAt ?? now });
            Changed();
        }
        catch (Ag1Exception failure) when (failure.Code == ErrorCodes.ProviderProfileInvalid)
        {
            // The optional "tested" badge must not turn a completed model request into a failure.
        }
    }

    /// <summary>
    /// Checks a connected provider's key, or an address, and reads its list of models again, recording both. A provider this build
    /// has no catalog entry for, or that is not connected, is refused.
    /// </summary>
    /// <exception cref="Ag1Exception">With <c>AG1-JRN-016</c>: no such provider; with <c>AG1-PRV-013</c>: it has no key to check.</exception>
    public async Task<ProviderView> CheckAsync(string providerId, CancellationToken cancellationToken)
    {
        await Changes.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await CheckCurrentAsync(providerId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Changes.Release();
        }
    }

    private async Task<ProviderView> CheckCurrentAsync(string providerId, CancellationToken cancellationToken)
    {
        if (Snapshot().Provider(providerId) is { Kind: ProviderWords.Local })
        {
            await RefreshAsync([], force: true, cancellationToken).ConfigureAwait(false);
            return Snapshot().Provider(providerId) ?? throw new Ag1Exception(ErrorCodes.EntityNotFound, $"The server '{providerId}' no longer answers on this PC.");
        }

        CatalogFile file = CustomServers.Find(Catalog, Store, providerId) ?? throw NotFound(providerId);
        await ReadKeysAsync([], cancellationToken).ConfigureAwait(false);
        ProviderView view = Snapshot().Provider(providerId)!;
        if (!view.Connected)
        {
            throw new Ag1Exception(ErrorCodes.SecretUnavailable, string.Equals(file.Provider.Kind, ProviderWords.Address, StringComparison.Ordinal) ? "No address is set up; add one first." : $"No key for {file.Provider.DisplayName} is stored; add one first.");
        }

        Uri baseUrl = new(string.Equals(file.Provider.Kind, ProviderWords.Address, StringComparison.Ordinal) ? Store.Get(providerId).BaseUrl! : file.Provider.BaseUrl!);
        CheckResult result = await KeyCheck.RunAsync(Egress, Time, file.Provider, baseUrl, ScopeOf(file.Provider, baseUrl), HasKey(providerId) ? providerId : null, cancellationToken).ConfigureAwait(false);
        Record(providerId, result, keySaved: false);
        return Snapshot().Provider(providerId)!;
    }

    /// <summary>Records a check's outcome and, when it read one, the list of models.</summary>
    public void Record(string providerId, CheckResult result, bool keySaved, string? baseUrl = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        DateTimeOffset now = Time.GetUtcNow();
        Store.Update(providerId, record => record with
        {
            KeySavedAt = keySaved ? now : baseUrl is not null ? null : record.KeySavedAt,
            CheckedAt = now,
            Check = result.Check,
            CheckWords = result.Words,
            BaseUrl = baseUrl ?? record.BaseUrl,
            ModelsFetchedAt = result.Models is null ? record.ModelsFetchedAt : now,
            ModelsComplete = result.Models is null ? record.ModelsComplete : result.Complete,
            Models = result.Models ?? record.Models,
        });
        Changed();
    }

    /// <summary>The scope of a request to <paramref name="provider"/> at <paramref name="baseUrl"/>: its origin, on this PC or the owner's network for an address there.</summary>
    public static EgressScope ScopeOf(CatalogProvider provider, Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(baseUrl);
        (bool local, bool isPrivate) = string.Equals(provider.Kind, ProviderWords.Address, StringComparison.Ordinal) ? DirectoryBuilder.NetworkOf(baseUrl) : (false, false);
        return new EgressScope([baseUrl.GetLeftPart(UriPartial.Authority)], local, isPrivate);
    }

    /// <summary>Whether <paramref name="origin"/> is one the detector looks at: loopback, at a port the catalog names.</summary>
    public bool Detects(string origin) => _detector?.IsCandidate(origin) == true;

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        Task[] running;
        lock (_gate)
        {
            running = [.. _background];
        }

        try
        {
            await Task.WhenAll(running).ConfigureAwait(false);
        }
        catch (Exception ended) when (ended is OperationCanceledException or Ag1Exception or IOException)
        {
            // A refresh that ends with the Host changes nothing that matters.
        }

        _stop.Dispose();
        Changes.Dispose();
    }

    private static Ag1Exception NotFound(string providerId) =>
        new(ErrorCodes.EntityNotFound, $"There is no provider '{providerId}'; there are {string.Join(", ", ShippedCatalog.Order)}.");

    private async Task ReadKeysAsync(IEnumerable<string> names, CancellationToken cancellationToken)
    {
        long changed;
        lock (_gate)
        {
            changed = _keysChanged;
        }

        var read = new Dictionary<string, SecretStatus>(StringComparer.Ordinal);
        foreach (string name in CustomServers.All(Catalog, Store).Select(static file => file.Provider.Id).Concat(names).Distinct(StringComparer.Ordinal))
        {
            try
            {
                read[name] = await _secrets.StatusAsync(SecretNames.ProviderKind, name, cancellationToken).ConfigureAwait(false);
            }
            catch (Ag1Exception)
            {
                // A name the vault refuses, or a vault Windows refused: as if no key were stored.
            }
        }

        lock (_gate)
        {
            // A read begun before a key changed is older than the change: it is dropped, and the next refresh reads the vault again
            // (2026-12-10: the start's read, ended after a key was set, hid the key for ten seconds).
            if (changed != _keysChanged)
            {
                return;
            }

            _keys = read;
            _keysAt = Time.GetUtcNow();
            _snapshot = null;
        }
    }

    private async Task FindAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<FoundServer> found = await _detector!.FindAsync(cancellationToken).ConfigureAwait(false);
        if (OffSamplingOf is { } samplingOf)
        {
            found = [.. found.Select(server => server with { Models = [.. server.Models.Select(model => model.ModelFile is { } file ? model with { OffSampling = samplingOf(file) } : model)] })];
        }

        if (LongAnswersOf is { } longAnswersOf)
        {
            found = [.. found.Select(server => server with { Models = [.. server.Models.Select(model => model.ModelFile is { } file ? model with { LongAnswers = longAnswersOf(file) } : model)] })];
        }

        // A model whose file gave no answer but whose server said its family (Strata, 2026-12-10) gets that family's facts, which need no
        // library; a file that answers keeps its own.
        found = [.. found.Select(static server => server with { Models = [.. server.Models.Select(static model => model is { Family: { } family, OffSampling: null, LongAnswers: false }
            ? model with { OffSampling = PublisherSampling.OffOfFamily(family), LongAnswers = PublisherSampling.IsQwen4Family(family) }
            : model)] })];

        lock (_gate)
        {
            _found = found;
            _foundAt = Time.GetUtcNow();
            _snapshot = null;
        }
    }

    /// <summary>Reads again, in the background, each connected provider's list that is older than <see cref="ListFor"/>.</summary>
    private void RefreshListsInBackground()
    {
        if (!_readLists)
        {
            return;
        }

        DateTimeOffset now = Time.GetUtcNow();
        foreach (ProviderView view in Snapshot().Providers.Where(view => !string.Equals(view.Kind, ProviderWords.Local, StringComparison.Ordinal) && view.Connected && now - Latest(view.Record) >= ListFor))
        {
            lock (_gate)
            {
                if (!_listing.Add(view.Id))
                {
                    continue;
                }
            }

            string id = view.Id;
            Track(Task.Run(
                async () =>
                {
                    try
                    {
                        await CheckAsync(id, _stop.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            _listing.Remove(id);
                        }
                    }
                },
                _stop.Token));
        }
    }

    /// <summary>When the provider was last read or tried: a provider that cannot be reached is tried again a day later, not at every list.</summary>
    private static DateTimeOffset Latest(ProviderRecord record) =>
        new[] { record.ModelsFetchedAt, record.CheckedAt }.Max() ?? DateTimeOffset.MinValue;

    private void Track(Task task)
    {
        lock (_gate)
        {
            _background.RemoveAll(static done => done.IsCompleted);
            _background.Add(task.ContinueWith(static ran => _ = ran.Exception, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default));
        }
    }
}
