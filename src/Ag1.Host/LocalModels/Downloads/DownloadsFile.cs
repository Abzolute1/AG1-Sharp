namespace Ag1.Host.LocalModels.Downloads;

/// <summary>The form of <c>local\downloads.json</c>.</summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Downloads">Every download, oldest first.</param>
/// <param name="Next">The number the next download's id takes.</param>
internal sealed record DownloadsFile(int Version, IReadOnlyList<DownloadRecord>? Downloads = null, int Next = 1);
