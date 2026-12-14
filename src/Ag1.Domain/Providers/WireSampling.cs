namespace Ag1.Domain.Providers;

/// <summary>
/// Sampling a request carries for one level of a model (2026-12-04, D-P8-94): a model card that gives other values for its no-reasoning
/// mode than the ones its server was started with, such as Qwen 4's temperature 0.7, top-p 0.8 and top-k 20. No other member is sent.
/// </summary>
/// <param name="Temperature">The temperature, 0 to 2.</param>
/// <param name="TopP">The top-p, above 0 and at most 1.</param>
/// <param name="TopK">The top-k, 1 to 1000.</param>
public sealed record WireSampling(double Temperature, double TopP, int TopK)
{
    /// <summary>The first thing wrong with it, or null.</summary>
    public string? Check() =>
        double.IsFinite(Temperature) && Temperature is >= 0 and <= 2 && double.IsFinite(TopP) && TopP is > 0 and <= 1 && TopK is >= 1 and <= 1000
            ? null
            : "its sampling is a temperature of 0 to 2, a top-p above 0 and at most 1, and a top-k of 1 to 1000";
}
