namespace Ag1.Host.LocalModels.Sources;

/// <summary>The form of the shipped <c>HuggingFaceModels.json</c>.</summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Checked">When each entry was looked up.</param>
/// <param name="Note">How they were checked.</param>
/// <param name="Models">The recommended models.</param>
internal sealed record HfCatalogFile(int Version, string Checked, string Note, IReadOnlyList<HfCatalogEntry> Models);
