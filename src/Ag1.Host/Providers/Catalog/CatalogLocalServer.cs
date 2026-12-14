namespace Ag1.Host.Providers.Catalog;

/// <summary>A kind of model server on this PC, and how to read it: read-only GETs on loopback only.</summary>
/// <param name="Kind">Its kind: lower-case letters and digits, such as <c>llamacpp</c>.</param>
/// <param name="DisplayName">Its name for a person.</param>
/// <param name="Ports">The ports it listens on by default.</param>
/// <param name="Models">Where it lists its models.</param>
/// <param name="ChatPath">Its Chat Completions path.</param>
/// <param name="PerServer">Whether a server serves one model at a time, so that it is one entry of the picker however its model is named.</param>
/// <param name="Context">Where it says the context size it loaded; null when unknown.</param>
/// <param name="Levels">Where it says the reasoning levels of the loaded model; null when unknown.</param>
/// <param name="EffortPath">The request member that carries a level; null when unknown.</param>
/// <param name="OffInTemplate">
/// Where to read whether the model's template takes a word for no reasoning its levels do not list (D-P8-94); null when not looked for.
/// </param>
/// <param name="ModelFile">Where it names the file of the model it loaded, to know the model's family (D-P8-94); null when it does not.</param>
/// <param name="Alike">
/// The programs that answer its paths without being it, each told apart by what it says of itself; the first whose test holds is the
/// one found (2026-12-10). Null when none is known.
/// </param>
internal sealed record CatalogLocalServer(
    string Kind,
    string DisplayName,
    IReadOnlyList<int> Ports,
    CatalogLookup Models,
    string ChatPath,
    bool PerServer,
    CatalogLookup? Context = null,
    CatalogLookup? Levels = null,
    string? EffortPath = null,
    CatalogTemplateTest? OffInTemplate = null,
    CatalogLookup? ModelFile = null,
    IReadOnlyList<CatalogAlike>? Alike = null);
