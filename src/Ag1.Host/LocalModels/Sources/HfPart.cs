namespace Ag1.Host.LocalModels.Sources;

/// <summary>One file of a model on Hugging Face.</summary>
/// <param name="Path">Its path in the repository.</param>
/// <param name="Bytes">Its size.</param>
/// <param name="Sha256">Its SHA-256 as Hugging Face lists it; null when it lists none.</param>
internal sealed record HfPart(string Path, long Bytes, string? Sha256);
