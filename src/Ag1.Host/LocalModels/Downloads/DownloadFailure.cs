namespace Ag1.Host.LocalModels.Downloads;

/// <summary>A download that cannot go on: why, in words for the owner, and whether a resume can continue it.</summary>
internal sealed class DownloadFailure : Exception
{
    public DownloadFailure()
    {
    }

    public DownloadFailure(string message)
        : base(message)
    {
    }

    public DownloadFailure(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public DownloadFailure(string message, bool resumable, Exception? innerException = null)
        : base(message, innerException) => Resumable = resumable;

    /// <summary>Whether <c>download.resume</c> can continue from what was kept.</summary>
    public bool Resumable { get; }
}
