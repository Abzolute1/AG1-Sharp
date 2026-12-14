namespace Ag1.Domain.Tools;

/// <summary>
/// The files of the workspace that match given globs, each with its digest (P4.4 contract 9's baseline manifest; plan
/// revision 39, V5), sorted by the UTF-8 bytes of the path.
/// </summary>
/// <param name="Files">Each file and its SHA-256.</param>
/// <param name="Bytes">Their size in all.</param>
public sealed record WorkspaceManifest(IReadOnlyList<ManifestEntry> Files, long Bytes)
{
    /// <summary>Value equality, the files one by one.</summary>
    public bool Equals(WorkspaceManifest? other) => other is not null && Bytes == other.Bytes && Files.SequenceEqual(other.Files);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Files.Count, Bytes);
}
