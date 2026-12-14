namespace Ag1.Host.LocalModels.Sources;

/// <summary>A GGUF model in a Hugging Face repository: its first file's path and every part, in order.</summary>
/// <param name="Path">The file, or the first part of a split model.</param>
/// <param name="Parts">Every file of it.</param>
internal sealed record HfFile(string Path, IReadOnlyList<HfPart> Parts)
{
    /// <summary>Its size, every part counted.</summary>
    public long Bytes => Parts.Sum(static part => part.Bytes);
}
