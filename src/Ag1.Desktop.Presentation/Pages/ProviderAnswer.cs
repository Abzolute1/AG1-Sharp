namespace Ag1.Desktop.Presentation.Pages;

/// <summary>What the Host answered to a provider operation (v11, stage D): whether it took it, and its words or the provider's.</summary>
/// <param name="Ok">Whether it was done.</param>
/// <param name="Words">What to say: empty on success, the reason otherwise, in the Host's or the provider's own words.</param>
public sealed record ProviderAnswer(bool Ok, string Words)
{
    /// <summary>Done, with nothing to say.</summary>
    public static ProviderAnswer Done { get; } = new(true, string.Empty);
}
