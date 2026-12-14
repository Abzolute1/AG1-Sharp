namespace Ag1.Domain.Providers;

/// <summary>Whether a refusal may fall back on the provider's side (contract 5).</summary>
public enum RefusalFallback
{
    /// <summary>The provider's own fallback is asked for.</summary>
    Default = 0,

    /// <summary>No fallback is asked for.</summary>
    Off,
}
