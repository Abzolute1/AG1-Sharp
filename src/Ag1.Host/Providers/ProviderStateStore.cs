using System.Text.Json;

namespace Ag1.Host.Providers;

/// <summary>
/// <c>provider-state.json</c> in the data folder (provider setup of 2026-12-03): the Host's own record of each provider (when its key
/// was saved and checked, whether a turn has completed with it, the list of models it last gave) and the owner's on/off of each model
/// in the picker. The Host alone writes it, whole and then moved into place; one it cannot read is as if empty, and is written again
/// at the next change. It holds no key.
/// </summary>
internal sealed class ProviderStateStore
{
    private readonly Lock _gate = new();
    private readonly string _path;
    private ProviderStateFile? _state;

    /// <summary>A store in <paramref name="dataDirectory"/>.</summary>
    public ProviderStateStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _path = Path.Combine(dataDirectory, "provider-state.json");
    }

    /// <summary>The record of <paramref name="providerId"/>; an empty one when there is none.</summary>
    public ProviderRecord Get(string providerId)
    {
        lock (_gate)
        {
            return Read().Providers is { } providers && providers.TryGetValue(providerId, out ProviderRecord? record) ? record : new ProviderRecord();
        }
    }

    /// <summary>The owner's on/off of every model they turned on or off.</summary>
    public IReadOnlyDictionary<string, bool> Shown()
    {
        lock (_gate)
        {
            return Read().Shown ?? new Dictionary<string, bool>(StringComparer.Ordinal);
        }
    }

    /// <summary>Changes the record of <paramref name="providerId"/>; a failed write leaves the change in memory, to be written with the next.</summary>
    public ProviderRecord Update(string providerId, Func<ProviderRecord, ProviderRecord> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            ProviderStateFile state = Read();
            var providers = new Dictionary<string, ProviderRecord>(state.Providers ?? new Dictionary<string, ProviderRecord>(StringComparer.Ordinal), StringComparer.Ordinal);
            ProviderRecord next = change(providers.TryGetValue(providerId, out ProviderRecord? had) ? had : new ProviderRecord());
            providers[providerId] = next;
            Write(state with { Providers = providers });
            return next;
        }
    }

    /// <summary>Sets the owner's on/off of model <paramref name="id"/>.</summary>
    public void Show(string id, bool shown)
    {
        lock (_gate)
        {
            ProviderStateFile state = Read();
            var all = new Dictionary<string, bool>(state.Shown ?? new Dictionary<string, bool>(StringComparer.Ordinal), StringComparer.Ordinal) { [id] = shown };
            Write(state with { Shown = all });
        }
    }

    private ProviderStateFile Read()
    {
        if (_state is not null)
        {
            return _state;
        }

        try
        {
            _state = File.Exists(_path) && JsonSerializer.Deserialize(File.ReadAllBytes(_path), ProviderStateJsonContext.Default.ProviderStateFile) is { Version: 1 } read
                ? read
                : new ProviderStateFile(1);
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            _state = new ProviderStateFile(1);
        }

        return _state;
    }

    private void Write(ProviderStateFile state)
    {
        _state = state;
        try
        {
            string temporary = _path + ".new";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(state, ProviderStateJsonContext.Default.ProviderStateFile));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            // The Host's own record: kept in memory, and written whole with the next change.
        }
    }
}
