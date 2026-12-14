namespace Ag1.Host.Mcp.Catalog;

/// <summary>A package to install and run on this PC.</summary>
/// <param name="RegistryType"><c>npm</c>, <c>pypi</c>, <c>oci</c>, <c>nuget</c>, <c>mcpb</c> or another.</param>
/// <param name="Identifier">Its name in that registry, or its image or file.</param>
/// <param name="Version">Its version as the registry gives it; null for none.</param>
/// <param name="RuntimeHint">What its publisher runs it with, such as <c>npx</c>; null for none.</param>
/// <param name="Transport"><c>stdio</c>, <c>streamable-http</c> or <c>sse</c>.</param>
/// <param name="FileSha256">A file's SHA-256 as the registry gives it; null for none.</param>
/// <param name="RuntimeArguments">Arguments for what runs it.</param>
/// <param name="PackageArguments">Arguments for the server.</param>
/// <param name="Environment">Its environment variables.</param>
internal sealed record CatalogPackage(string RegistryType, string Identifier, string? Version, string? RuntimeHint, string Transport, string? FileSha256, IReadOnlyList<CatalogArgument> RuntimeArguments, IReadOnlyList<CatalogArgument> PackageArguments, IReadOnlyList<CatalogSetting> Environment)
{
    /// <summary>Everything the owner gives for it.</summary>
    public IReadOnlyList<CatalogInput> Inputs =>
        [.. Environment.SelectMany(static setting => setting.Inputs).Concat(RuntimeArguments.Concat(PackageArguments).SelectMany(static argument => argument.Inputs)).DistinctBy(static input => input.Name, StringComparer.Ordinal)];
}
