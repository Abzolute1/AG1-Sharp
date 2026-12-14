using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;

namespace Ag1.Domain.Providers;

/// <summary>
/// The retry policy of a model request (design spec P5.4 contract 9; plan revision 64,
/// design notes C1). Only <see cref="ErrorClass.Transient"/> is retried, at most
/// <see cref="MaxAttempts"/> attempts in all. The wait before the next attempt is full-jitter exponential backoff with
/// a base of 1 s and a cap of 60 s, unless the provider's <c>Retry-After</c> names one of at most 300 s, which replaces it;
/// a longer one gives up at once.
/// </summary>
public static class RetryPolicy
{
    /// <summary>The most attempts one request gets: the first and three retries.</summary>
    public const int MaxAttempts = 4;

    /// <summary>The backoff's base, in milliseconds.</summary>
    public const int BaseDelayMs = 1_000;

    /// <summary>The backoff's cap, in milliseconds.</summary>
    public const int MaxDelayMs = 60_000;

    /// <summary>The longest <c>Retry-After</c> honoured, in milliseconds.</summary>
    public const int MaxRetryAfterMs = 300_000;

    private static readonly SearchValues<char> Digits = SearchValues.Create("0123456789");

    private static readonly string[] HttpDates =
    [
        "ddd, dd MMM yyyy HH:mm:ss 'GMT'", // IMF-fixdate
        "dddd, dd-MMM-yy HH:mm:ss 'GMT'", // RFC 850
        "ddd MMM d HH:mm:ss yyyy", // asctime, its day padded with a space
    ];

    /// <summary>
    /// What follows attempt <paramref name="failedAttempt"/> (1 for the first) of a request whose response failed with
    /// <paramref name="errorClass"/>. Randomness is drawn from <paramref name="random"/> only when the computed delay is used.
    /// </summary>
    public static RetryDecision Decide(int failedAttempt, ErrorClass errorClass, int? retryAfterMs, IRandomSource random)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failedAttempt, 1);
        ArgumentNullException.ThrowIfNull(random);
        if (errorClass != ErrorClass.Transient || failedAttempt >= MaxAttempts)
        {
            return RetryDecision.GiveUp;
        }

        if (retryAfterMs is { } asked)
        {
            return asked <= MaxRetryAfterMs ? RetryDecision.After(Math.Max(0, asked)) : RetryDecision.GiveUp;
        }

        return RetryDecision.After(ComputedDelayMs(failedAttempt, random));
    }

    /// <summary>
    /// <c>min(60 s, 1 s × 2^(n−1)) × U</c> in whole milliseconds, rounded down, after attempt <paramref name="failedAttempt"/>
    /// failed; <c>U</c> is the top 53 bits of 8 bytes of <paramref name="random"/>, read little-endian, times 2^−53.
    /// </summary>
    public static int ComputedDelayMs(int failedAttempt, IRandomSource random)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failedAttempt, 1);
        ArgumentNullException.ThrowIfNull(random);
        long cap = Math.Min(MaxDelayMs, (long)BaseDelayMs << Math.Min(failedAttempt - 1, 30));
        Span<byte> bytes = stackalloc byte[8];
        random.Fill(bytes);
        ulong unit = BinaryPrimitives.ReadUInt64LittleEndian(bytes) >> 11;
        return (int)(((UInt128)(ulong)cap * unit) >> 53);
    }

    /// <summary>
    /// The wait a <c>Retry-After</c> value names, in milliseconds, or null when it names none. Delta-seconds are ASCII digits;
    /// an HTTP date is read as UTC, relative to <paramref name="now"/>, and rounded up to the millisecond. A date in the past is
    /// 0, and a wait too long for an <see cref="int"/> is <see cref="int.MaxValue"/>.
    /// </summary>
    public static int? ParseRetryAfterMs(string? value, DateTimeOffset now)
    {
        string text = value?.Trim(' ', '\t') ?? string.Empty;
        if (text.Length == 0)
        {
            return null;
        }

        if (text.AsSpan().ContainsAnyExcept(Digits))
        {
            return DateTimeOffset.TryParseExact(text, HttpDates, CultureInfo.InvariantCulture, DateTimeStyles.AllowInnerWhite | DateTimeStyles.AssumeUniversal, out DateTimeOffset date)
                ? Clamp(Math.Ceiling((date - now).TotalMilliseconds))
                : null;
        }

        return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seconds) && seconds <= int.MaxValue / 1_000
            ? (int)(seconds * 1_000)
            : int.MaxValue;
    }

    private static int Clamp(double milliseconds) =>
        milliseconds <= 0 ? 0 : milliseconds >= int.MaxValue ? int.MaxValue : (int)milliseconds;
}
