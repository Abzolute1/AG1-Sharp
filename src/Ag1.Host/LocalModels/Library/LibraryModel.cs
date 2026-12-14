using Ag1.Host.LocalModels.Gguf;

namespace Ag1.Host.LocalModels.Library;

/// <summary>A model of the library as it is now on disk.</summary>
/// <param name="Entry">Its entry.</param>
/// <param name="Parts">Its files: one, or every part of a split model in order; empty when it is missing.</param>
/// <param name="Bytes">Its size on disk, every part counted.</param>
/// <param name="Facts">What its header says; null when it is missing or could not be read.</param>
/// <param name="Problem">Why it is missing or could not be read, in words; null when it is fine.</param>
/// <param name="Projector">The vision projector beside it (an <c>mmproj</c> file), if any.</param>
internal sealed record LibraryModel(LibraryEntry Entry, IReadOnlyList<string> Parts, long Bytes, GgufFacts? Facts, string? Problem, string? Projector)
{
    /// <summary>Whether its file is not where it was, and was not found again.</summary>
    public bool Missing => Parts.Count == 0;
}
