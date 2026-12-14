namespace Ag1.Host.LocalModels.Library;

/// <summary>One model of the library: a file used where it lies, never copied or moved.</summary>
/// <param name="Id">Its identity (<see cref="ModelFiles.Identity(string)"/>).</param>
/// <param name="Path">Where it was last found: the file, or the first part of a split model.</param>
/// <param name="Source">How it came: <c>added</c>, <c>folder</c>, <c>downloaded</c> or <c>imported</c>.</param>
/// <param name="AddedUtc">When it came.</param>
/// <param name="Length">The length of its file (its first part), by which a moved file is looked for before its identity is computed.</param>
internal sealed record LibraryEntry(string Id, string Path, string Source, DateTimeOffset AddedUtc, long Length);
