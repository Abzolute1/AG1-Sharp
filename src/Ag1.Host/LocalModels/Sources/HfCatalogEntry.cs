namespace Ag1.Host.LocalModels.Sources;

/// <summary>One recommended model of the shipped <c>HuggingFaceModels.json</c>.</summary>
/// <param name="Id">Its id in the list.</param>
/// <param name="Title">Its name.</param>
/// <param name="Repository">Its Hugging Face repository.</param>
/// <param name="File">Its file.</param>
/// <param name="Bytes">The file's size as Hugging Face lists it.</param>
/// <param name="Sha256">The file's SHA-256 as Hugging Face lists it.</param>
/// <param name="Quantisation">How its weights are stored.</param>
/// <param name="Licence">Its licence.</param>
/// <param name="Publisher">Who publishes it.</param>
/// <param name="Summary">What it is good for, in one line.</param>
/// <param name="Shape">Its shape, for the estimate before the download.</param>
internal sealed record HfCatalogEntry(string Id, string Title, string Repository, string File, long Bytes, string Sha256, string Quantisation, string Licence, string Publisher, string Summary, HfShape Shape);
