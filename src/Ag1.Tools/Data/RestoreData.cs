namespace Ag1.Tools.Data;

/// <summary>What <c>restore</c> did: whether it removed the file, and how many bytes it wrote otherwise.</summary>
public sealed record RestoreData(bool Removed, long Bytes);
