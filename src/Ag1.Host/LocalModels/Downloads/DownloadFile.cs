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
    /// <summary>Where it is fetched into until it is verified.</summary>
    public string PartPath() => Destination + ".part";
}
