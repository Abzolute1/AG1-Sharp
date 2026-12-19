using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Host.Providers;

/// <summary>
/// <c>provider-state.json</c> in the data folder (provider setup of 2026-12-03): the Host's own record of each provider (when its key
/// was saved and checked, whether a turn has completed with it, the list of models it last gave) and the owner's on/off of each model
/// in the picker. The Host alone writes it, whole and then moved into place; an unreadable file is preserved until repaired. It holds no key.
/// </summary>
internal sealed class ProviderStateStore
{
    private readonly Lock _gate = new();
    private readonly string _path;
    private ProviderStateFile? _state;
    private bool _damaged;

    public string[] ServerIds()
    {
        lock (_gate)
        {
            return Read().Providers is { } all ? [.. all.Where(static pair => pair.Value.BaseUrl is not null && CustomServers.Named(pair.Key)).Select(static pair => pair.Key)] : [];
        }
    }

    /// <summary>Check the complete atomic write path before touching a vault entry.</summary>
    public void PrepareChange()
    {
        lock (_gate)
        {
            Write(Read());
        }
    }

    public void EnsureWritable()
    {
        lock (_gate)
        {
            _ = Read();
            if (_damaged)
            {
                throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, "The saved provider list is unreadable. Repair provider-state.json and restart the Host before changing providers.");
            }
        }
    }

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

    /// <summary>Changes the record of <paramref name="providerId"/>; publishes the change in memory only after the file is replaced.</summary>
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
            _state = JsonSerializer.Deserialize(File.ReadAllBytes(_path), ProviderStateJsonContext.Default.ProviderStateFile);
            if (_state is not { Version: 1 } || _state.Providers?.Values.Any(static entry => entry is null) == true)
            {
                throw new JsonException("Invalid provider state.");
            }
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            _state = new ProviderStateFile(1);
        }
        catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
        {
            _damaged = true;
            _state = new ProviderStateFile(1);
        }

        return _state;
    }

    private void Write(ProviderStateFile state)
    {
        EnsureWritable();
        try
        {
            string temporary = _path + ".new";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(state, ProviderStateJsonContext.Default.ProviderStateFile));
            File.Move(temporary, _path, overwrite: true);
            _state = state;
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            throw new Ag1Exception(ErrorCodes.ProviderProfileInvalid, "The provider list could not be saved. Check permissions and available disk space, then retry.", failed);
        }
    }
}
