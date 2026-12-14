namespace Ag1.Contracts.Ipc;

/// <summary><c>download.cancel</c>, <c>download.resume</c> and <c>download.discard</c>.</summary>
/// <param name="Id">The download.</param>
public sealed record DownloadRefBody(string Id);

/// <summary>The answer of <c>download.list</c> and <c>download.discard</c>.</summary>
/// <param name="Downloads">Every download, newest first.</param>
public sealed record DownloadListBody(IReadOnlyList<DownloadBody> Downloads);

/// <summary>
/// Where one download is: the answer of the methods that start, stop or resume one, and the body of the <c>download.progress</c>
/// event, which comes at a steady rate (four a second) while it runs and at every change of stage.
/// </summary>
/// <param name="Id">Its id.</param>
/// <param name="Kind"><c>llamacpp</c> or <c>model</c>.</param>
/// <param name="Title">What it fetches, for a person: <c>llama.cpp b12606 (CUDA 12)</c>, <c>Qwen3-8B-Q4_K_M.gguf</c>.</param>
/// <param name="Stage">One of <see cref="DownloadStages"/>.</param>
/// <param name="BytesDone">The bytes fetched so far, every file counted; while verifying, the bytes checked of the file being checked.</param>
/// <param name="BytesTotal">The bytes to fetch, or while verifying the size of the file being checked; null while unknown.</param>
/// <param name="BytesPerSecond">The speed, smoothed over the last seconds; 0 when not fetching.</param>
/// <param name="SecondsLeft">The time left at that speed; null when unknown.</param>
/// <param name="FileIndex">The file being fetched, from 1.</param>
/// <param name="FileCount">How many files it fetches.</param>
/// <param name="Reason">In words: why it failed or stopped, or once ready what it made (<c>llama.cpp b12606 (CUDA 12) is ready and is the default backend.</c>); null otherwise.</param>
/// <param name="Result">What it made once ready, for a client to act on: the model's file (full path), or the backend's id; never a sentence.</param>
/// <param name="Resumable">Whether <c>download.resume</c> can continue it.</param>
public sealed record DownloadBody(
    string Id,
    string Kind,
    string Title,
    string Stage,
    long BytesDone,
    double BytesPerSecond,
    int FileIndex,
    int FileCount,
    long? BytesTotal = null,
    double? SecondsLeft = null,
    string? Reason = null,
    string? Result = null,
    bool Resumable = false);

/// <summary>The stages of a download on the wire.</summary>
public static class DownloadStages
{
    /// <summary>Finding the file: following the source's links and reading its size.</summary>
    public const string Resolving = "resolving";

    /// <summary>Fetching bytes.</summary>
    public const string Downloading = "downloading";

    /// <summary>Checking the file against the checksum its source publishes.</summary>
    public const string Verifying = "verifying";

    /// <summary>Unpacking an archive into a new backend folder.</summary>
    public const string Unpacking = "unpacking";

    /// <summary>Done: the file or the backend is ready.</summary>
    public const string Ready = "ready";

    /// <summary>Stopped by the owner, or by the Host's closing; what was fetched is kept for a resume.</summary>
    public const string Stopped = "stopped";

    /// <summary>Failed; the reason says why in words.</summary>
    public const string Failed = "failed";
}

/// <summary><c>huggingface.resolve</c>: a repository (<c>Qwen/Qwen3-8B-GGUF</c>), a file in one (<c>Qwen/Qwen3-8B-GGUF/Qwen3-8B-Q4_K_M.gguf</c>), or a link to either.</summary>
/// <param name="Reference">What the owner pasted.</param>
public sealed record HuggingFaceRefBody(string Reference);

/// <summary><c>huggingface.download</c>: a model of the recommended list by its id, or a pasted reference to one file.</summary>
/// <param name="CatalogId">A recommended model's id; null for a pasted reference.</param>
/// <param name="Reference">A repository/file reference or link; null for a recommended model.</param>
/// <param name="Folder">Where to put it; null for the models folder.</param>
public sealed record HuggingFaceDownloadBody(string? CatalogId = null, string? Reference = null, string? Folder = null);

/// <summary>The answer of <c>huggingface.catalog</c>.</summary>
/// <param name="Models">The recommended models.</param>
/// <param name="Folder">Where a downloaded model goes.</param>
public sealed record HuggingFaceCatalogBody(IReadOnlyList<HuggingFaceModelBody> Models, string Folder);

/// <summary>The answer of <c>huggingface.resolve</c>: the GGUF files of the repository, each with its fit on this PC.</summary>
/// <param name="Repository">The repository.</param>
/// <param name="Licence">Its licence, as it states it; null when it does not.</param>
/// <param name="Files">Its GGUF model files (split parts listed once, by their first part).</param>
public sealed record HuggingFaceResolvedBody(string Repository, IReadOnlyList<HuggingFaceModelBody> Files, string? Licence = null);

/// <summary>One model file on Hugging Face.</summary>
/// <param name="Id">For a recommended model, its id; else <c>repository/file</c>.</param>
/// <param name="Title">Its name for a person.</param>
/// <param name="Repository">The repository.</param>
/// <param name="File">The file, or the first part of a split one.</param>
/// <param name="Bytes">Its size, every part counted.</param>
/// <param name="Quantisation">How its weights are stored.</param>
/// <param name="Licence">Its licence line.</param>
/// <param name="Publisher">Who publishes it.</param>
/// <param name="Summary">What it is good for, in one line; null for none.</param>
/// <param name="Fit">Whether it fits this PC, known before the download.</param>
/// <param name="InLibrary">Whether a file of that name is in the models folder already.</param>
public sealed record HuggingFaceModelBody(string Id, string Title, string Repository, string File, long Bytes, string Publisher, FitBody Fit, string? Quantisation = null, string? Licence = null, string? Summary = null, bool InLibrary = false);
