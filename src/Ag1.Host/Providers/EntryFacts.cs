using Ag1.Contracts.Model;

namespace Ag1.Host.Providers;

/// <summary>
/// What the picker knows of one profile of the catalog view (provider setup of 2026-12-03): the directory's model it reaches, if any;
/// whether a session can use it now; and whether its reasoning follows the shipped catalog (a built-in or discovered profile) or the
/// owner's own words (the owner's profile, or a test's composed one), as before the catalog.
/// </summary>
/// <param name="Model">The directory's model; null for a model it does not know.</param>
/// <param name="Available">Whether a session can use it now.</param>
/// <param name="Wired">Whether its reasoning follows the catalog.</param>
/// <param name="Variant">For the library's model on this PC: how its weights are stored; null otherwise.</param>
internal sealed record EntryFacts(DirectoryModel? Model, bool Available, bool Wired, string? Variant = null)
{
    /// <summary>The levels a session may choose: the catalog's when wired (none for a model it does not know), else every effort word.</summary>
    public IReadOnlyList<string> Choosable => Wired ? Model?.Facts.Choosable ?? [] : ModelEffortWords.All;
}
