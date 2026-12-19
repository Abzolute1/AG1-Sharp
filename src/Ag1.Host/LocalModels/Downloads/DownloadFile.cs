namespace Ag1.Host.LocalModels.Downloads;

/// <summary>One file of a download.</summary>
/// <param name="Url">Where it is fetched from: an <c>https</c> link of the source.</param>
/// <param name="Name">Its name, for a person.</param>
/// <param name="Destination">Where it lies once verified; it is fetched into <c>Destination.part</c> until then.</param>
/// <param name="Bytes">Its size as the source publishes it; null when unknown until the server says.</param>
/// <param name="Sha256">Its SHA-256 as the source publishes it, in lower-case hexadecimal; null when the source publishes none.</param>
/// <param name="ETag">The server's tag of the file when it was first fetched; a resume whose tag differs starts the file again.</param>
/// <param name="Done">Whether it is fetched, verified and in place.</param>
internal sealed record DownloadFile(string Url, string Name, string Destination, long? Bytes, string? Sha256, string? ETag = null, bool Done = false)
{
    /// <summary>
    /// Whether this download created its temporary file or moved it into place. False for a new
    /// request and for files that already existed. Older saved transfers have no such flag.
    /// </summary>
    public bool? CreatedByDownload { get; init; }

    /// <summary>Length and last write time when this transfer closed the file. Absent during active writes.</summary>
    public long? SavedBytes { get; init; }

    public long? SavedWriteTicks { get; init; }

    /// <summary>Do not adopt or discard a file someone replaced while the transfer was stopped.</summary>
    public bool Unchanged(string path)
    {
        var info = new FileInfo(path);
        return info.Exists && !info.Attributes.HasFlag(FileAttributes.ReparsePoint)
            && (SavedBytes is null || (info.Length == SavedBytes && info.LastWriteTimeUtc.Ticks == SavedWriteTicks));
    }

    public DownloadFile RememberClosed()
    {
        var info = new FileInfo(Done ? Destination : PartPath());
        return info.Exists
            ? this with { SavedBytes = info.Length, SavedWriteTicks = info.LastWriteTimeUtc.Ticks }
            : this with { CreatedByDownload = false };
    }

    /// <summary>Where it is fetched into until it is verified.</summary>
    public string PartPath() => Destination + ".part";
}
