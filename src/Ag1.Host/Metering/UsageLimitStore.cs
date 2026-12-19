using System.Text.Json;
using Ag1.Domain.Errors;

namespace Ag1.Host.Metering;

/// <summary>
/// <c>usage-limits.json</c> in the data folder (the cost meter of 2026-12-03): the owner's spend limits, none by default. The Host alone
/// writes it, whole and then moved into place. Only an absent file means no stored policy. Failed reads are retried.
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

    private static bool Valid(long? value) => value is null
        || (value > 0 && value <= UsageMoney.MaxLimit * UsageMoney.PicosPerUnit && value % (UsageMoney.PicosPerUnit / 100) == 0);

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
                UsageLimitsFile? read = JsonSerializer.Deserialize(File.ReadAllBytes(_path), UsageJsonContext.Default.UsageLimitsFile);
                if (read is not { Version: 1, Currency: Currency } || !Valid(read.SessionPicos) || !Valid(read.DayPicos))
                {
                    throw new JsonException("Invalid spend limits.");
                }

                _limits = read;
            }
            catch (FileNotFoundException)
            {
                _limits = new UsageLimitsFile(1, Currency);
            }
            catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
            {
                throw new Ag1Exception(ErrorCodes.SpendLimitsUnsaved,
                    "AG1 could not read usage-limits.json. Paid requests are paused. Restore that file or replace both limits with ag1s usage limit --session <USD> --day <USD>.", unreadable);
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
