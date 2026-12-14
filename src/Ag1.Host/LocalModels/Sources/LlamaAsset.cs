namespace Ag1.Host.LocalModels.Sources;

/// <summary>One file of a release.</summary>
/// <param name="Name">Its name, such as <c>llama-b12606-bin-win-cuda-12.4-x64.zip</c>.</param>
/// <param name="Bytes">Its size.</param>
/// <param name="Sha256">Its SHA-256, lower-case hexadecimal; null when GitHub gives none.</param>
internal sealed record LlamaAsset(string Name, long Bytes, string? Sha256);
