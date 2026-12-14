using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Host.Metering;

/// <summary>
/// <c>usage-limits.json</c> in the data folder (the cost meter of 2026-12-03): the owner's spend limits, none by default. The Host alone
/// writes it, whole and then moved into place. One it cannot read holds no limit, which is what it had before any was set; a write that
/// fails is the owner's error to see, and changes nothing.
/// </summary>
internal sealed class UsageLimitStore
{
    /// <summary>The one currency limits are set in: every price of the catalog is in it.</summary>
    public const string Currency = "USD";

    private readonly Lock _gate = new();
    private readonly string _path;
    private UsageLimitsFile? _limits;

    /// <summary>A store in <paramref name="dataDirectory"/>.</summary>
    public UsageLimitStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _path = Path.Combine(dataDirectory, "usage-limits.json");
    }

    /// <summary>The limits in force.</summary>
    public UsageLimitsFile Read()
    {
        lock (_gate)
        {
            if (_limits is not null)
            {
                return _limits;
            }

            try
            {
                _limits = File.Exists(_path) && JsonSerializer.Deserialize(File.ReadAllBytes(_path), UsageJsonContext.Default.UsageLimitsFile) is { Version: 1, Currency: Currency } read
                    && read.SessionPicos is null or > 0 && read.DayPicos is null or > 0
                        ? read
                        : new UsageLimitsFile(1, Currency);
            }
            catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
            {
                _limits = new UsageLimitsFile(1, Currency);
            }

            return _limits;
        }
    }

    /// <summary>Sets both limits; null is none.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.SpendLimitsUnsaved"/>: the file could not be written; the limits stay as they were.</exception>
    public UsageLimitsFile Set(long? sessionPicos, long? dayPicos)
    {
        var next = new UsageLimitsFile(1, Currency, sessionPicos, dayPicos);
        lock (_gate)
        {
            try
            {
                string temporary = _path + ".new";
                File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(next, UsageJsonContext.Default.UsageLimitsFile));
                File.Move(temporary, _path, overwrite: true);
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
            {
                throw new Ag1Exception(ErrorCodes.SpendLimitsUnsaved, $"The spend limits could not be saved ({failed.Message}); they are as they were.", failed);
            }

            _limits = next;
            return next;
        }
    }
}
