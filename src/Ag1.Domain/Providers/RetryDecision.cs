namespace Ag1.Domain.Providers;

/// <summary>What <see cref="RetryPolicy.Decide"/> says about a failed attempt: send the request again after a wait, or give up.</summary>
/// <param name="Retries">True when the request is sent again.</param>
/// <param name="DelayMs">The wait before the next attempt, in milliseconds; 0 when it gives up.</param>
public readonly record struct RetryDecision(bool Retries, int DelayMs)
{
    /// <summary>The failure surfaces as it is.</summary>
    public static RetryDecision GiveUp => default;

    /// <summary>The request is sent again after <paramref name="delayMs"/> milliseconds.</summary>
    public static RetryDecision After(int delayMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(delayMs);
        return new RetryDecision(Retries: true, delayMs);
    }
}
