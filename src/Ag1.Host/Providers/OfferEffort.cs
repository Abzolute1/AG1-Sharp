using Ag1.Contracts.Model;

namespace Ag1.Host.Providers;

/// <summary>
/// The effort of a decision card's request for a model (2026-12-11): the least level the model takes, so that three short fields do not wait
/// on long reasoning. A model whose reasoning follows the catalog is asked for the lowest of its levels, none at all when it lists none (so
/// nothing is sent); a profile outside the catalog's wiring, whose levels are not known, is asked for low, which every effort wire takes.
/// </summary>
internal static class OfferEffort
{
    /// <summary>The effort for a model with <paramref name="facts"/>.</summary>
    public static ModelEffort Of(EntryFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return Of(facts.Wired, facts.Choosable);
    }

    /// <summary>The effort for a model whose reasoning follows the catalog (<paramref name="wired"/>) with the levels <paramref name="choosable"/>.</summary>
    internal static ModelEffort Of(bool wired, IReadOnlyList<string> choosable)
    {
        if (!wired)
        {
            return ModelEffort.Low;
        }

        ModelEffort[] taken = [.. choosable.Select(static word => ModelEffortWords.TryParse(word, out ModelEffort level) ? level : ModelEffort.None).Where(static level => level != ModelEffort.None)];
        return taken.Length == 0 ? ModelEffort.None : taken.MinBy(Rank);
    }

    /// <summary>Where <paramref name="level"/> stands, the least first.</summary>
    internal static int Rank(ModelEffort level) => level switch
    {
        ModelEffort.Off => 0,
        ModelEffort.Minimal => 1,
        ModelEffort.Low => 2,
        ModelEffort.Medium => 3,
        ModelEffort.High => 4,
        ModelEffort.XHigh => 5,
        _ => 6,
    };
}
