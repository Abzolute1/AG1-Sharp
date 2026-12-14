using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Security.Windows.Paths;

namespace Ag1.Host.Images;

/// <summary>
/// Keeps the pictures a model shows (images out of 2026-12-05, rows D-P8-110 to D-P8-112) in the blob store, by their content's digest,
/// so that the transcript shows the same picture after a restart and after its file changed or went. A picture is judged by its bytes,
/// never its name: a PNG, JPEG, GIF, WebP or BMP is decoded by Windows within <see cref="ImageLimits.MaxSourceBytes"/> and
/// <see cref="ImageLimits.MaxSourcePixels"/>, scaled to fit <see cref="ImageCodec.MaxShownSide"/> and encoded again without its metadata;
/// an SVG drawing is kept as its text, at most <see cref="AnswerPictureWords.MaxSvgBytes"/>, and drawn only by the desktop's cleaner.
/// Nothing is ever fetched: a web address is said not to be loaded. A picture that cannot be shown is kept as the one sentence that says
/// why.
/// </summary>
internal sealed class PictureKeeper(IBlobStore blobs)
{
    /// <summary>The pictures <paramref name="answer"/> names, kept as they are now; files read in <paramref name="grant"/>'s folder.</summary>
    public async Task<IReadOnlyList<AnswerImage>> AnswerAsync(string answer, WorkspaceGrant? grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var kept = new List<AnswerImage>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        WorkspaceHandle? folder = null;
        try
        {
            foreach ((_, string target) in AnswerPictures.Find(answer))
            {
                string key = AnswerPictures.Key(target);
                if (!seen.Add(key))
                {
                    continue;
                }

                if (kept.Count >= AnswerPictures.MostPerAnswer)
                {
                    kept.Add(new AnswerImage(key, Problem: AnswerPictureWords.TooMany));
                    continue;
                }

                if (AnswerPictures.IsWeb(target))
                {
                    kept.Add(new AnswerImage(key, Problem: AnswerPictureWords.Web));
                }
                else if (AnswerPictures.IsData(target))
                {
                    kept.Add(await DataAsync(key, target, cancellationToken).ConfigureAwait(false));
                }
                else
                {
                    folder ??= Open(grant);
                    kept.Add(folder is null ? new AnswerImage(key, Problem: AnswerPictureWords.NoFolder) : await FileAsync(key, target, folder, grant!.RootPath, cancellationToken).ConfigureAwait(false));
                }
            }
        }
        finally
        {
            folder?.Dispose();
        }

        return kept;
    }

    /// <summary>A picture's bytes kept under <paramref name="key"/>; or, when they are not a picture that can be shown, the sentence that says why.</summary>
    public async Task<AnswerImage> KeepAsync(string key, byte[] bytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (ImageBytes.Sniff(bytes) is not null)
        {
            if (bytes.Length > AnswerPictureWords.MaxFileBytes)
            {
                return new AnswerImage(key, Problem: AnswerPictureWords.TooLarge);
            }

            try
            {
                (string mediaType, int width, int height, byte[] shown) = await ImageCodec.PrepareAsync(bytes, "picture", ImageCodec.MaxShownSide).ConfigureAwait(false);
                return new AnswerImage(key, (await StoreAsync(shown, cancellationToken).ConfigureAwait(false)).ToString(), width, height, mediaType);
            }
            catch (Ag1Exception)
            {
                return new AnswerImage(key, Problem: AnswerPictureWords.Unreadable);
            }
        }

        if (!ImageBytes.IsSvg(bytes))
        {
            return new AnswerImage(key, Problem: AnswerPictureWords.NotImage);
        }

        return bytes.Length > AnswerPictureWords.MaxSvgBytes
            ? new AnswerImage(key, Problem: AnswerPictureWords.SvgTooLarge)
            : new AnswerImage(key, (await StoreAsync(bytes, cancellationToken).ConfigureAwait(false)).ToString(), MediaType: ImageBytes.SvgType);
    }

    /// <summary>A picture given as base64, as a model's own image output and an MCP tool's image content carry it.</summary>
    public async Task<AnswerImage> Base64Async(string key, string base64, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(base64);
        if ((long)base64.Length * 3 / 4 > AnswerPictureWords.MaxFileBytes)
        {
            return new AnswerImage(key, Problem: AnswerPictureWords.TooLarge);
        }

        byte[] bytes = new byte[(base64.Length * 3 / 4) + 3];
        return Convert.TryFromBase64String(base64, bytes, out int written)
            ? await KeepAsync(key, bytes[..written], cancellationToken).ConfigureAwait(false)
            : new AnswerImage(key, Problem: AnswerPictureWords.BadData);
    }

    private async Task<AnswerImage> DataAsync(string key, string target, CancellationToken cancellationToken)
    {
        if (target.Length > AnswerPictures.MaxDataAddress)
        {
            return new AnswerImage(key, Problem: AnswerPictureWords.DataTooLarge);
        }

        int comma = target.IndexOf(',', StringComparison.Ordinal);
        string header = comma < 0 ? string.Empty : target[5..comma];
        return comma < 0 || !header.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || !header.EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
            ? new AnswerImage(key, Problem: AnswerPictureWords.BadData)
            : await Base64Async(key, target[(comma + 1)..], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The picture in the file <paramref name="target"/> names in the session's folder, read through the folder's own handle, which never follows a link out of it.</summary>
    private async Task<AnswerImage> FileAsync(string key, string target, WorkspaceHandle folder, string root, CancellationToken cancellationToken)
    {
        if ((Relative(target, root) ?? Relative(target, folder.RootPath)) is not { } path)
        {
            return new AnswerImage(key, Problem: AnswerPictureWords.Outside);
        }

        byte[]? bytes;
        try
        {
            FileStream file = OpenRead(folder, path);
            await using (file.ConfigureAwait(false))
            {
                bytes = await ImageBytes.ReadAtMostAsync(file, AnswerPictureWords.MaxFileBytes, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (WorkspacePathException refused)
        {
            return new AnswerImage(key, Problem: Refusal(refused.Code));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return new AnswerImage(key, Problem: AnswerPictureWords.Unreadable);
        }

        return bytes is null ? new AnswerImage(key, Problem: AnswerPictureWords.TooLarge) : await KeepAsync(key, bytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The file at <paramref name="path"/>; a name written with <c>%20</c> and the like is looked for as it is, then decoded.</summary>
    private static FileStream OpenRead(WorkspaceHandle folder, string path)
    {
        try
        {
            return folder.OpenRead(path);
        }
        catch (WorkspacePathException missing) when (missing.Code == ErrorCodes.PathNotFound && path.Contains('%', StringComparison.Ordinal) && Uri.UnescapeDataString(path) is var decoded && !string.Equals(decoded, path, StringComparison.Ordinal))
        {
            return folder.OpenRead(decoded);
        }
    }

    /// <summary>What a refused path says: no such file, a file that cannot be read, or one outside the folder.</summary>
    private static string Refusal(ErrorCode code) =>
        code == ErrorCodes.PathNotFound || code == ErrorCodes.PathWrongKind ? AnswerPictureWords.Missing
        : code == ErrorCodes.PathAccessDenied || code == ErrorCodes.PathIoFailed ? AnswerPictureWords.Unreadable
        : AnswerPictureWords.Outside;

    /// <summary>
    /// <paramref name="target"/> as a path inside the folder at <paramref name="root"/>, with <c>/</c> between its parts: a relative path
    /// as it is, an absolute path or a <c>file:</c> address only when it is below the root; null for anything else.
    /// </summary>
    internal static string? Relative(string target, string root)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(root);
        string path = target;
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(path, UriKind.Absolute, out Uri? address) || !address.IsFile || address.IsUnc)
            {
                return null;
            }

            path = address.LocalPath;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        if (Path.IsPathFullyQualified(path))
        {
            string full = Path.GetFullPath(path);
            string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(WithoutPrefix(root)));
            if (full.Length <= folder.Length + 1 || !full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || full[folder.Length] is not ('\\' or '/'))
            {
                return null;
            }

            path = full[(folder.Length + 1)..];
        }
        else if (Path.IsPathRooted(path))
        {
            // A path from the drive's root or of another drive's current folder (\x or C:x) is not one of the folder's.
            return null;
        }

        path = path.Replace('\\', '/');
        while (path.StartsWith("./", StringComparison.Ordinal))
        {
            path = path[2..];
        }

        return path.Length == 0 ? null : path;
    }

    /// <summary>A final path as Windows gives it, <c>\\?\C:\x</c>, as the plain path <c>C:\x</c>.</summary>
    private static string WithoutPrefix(string root) =>
        root.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + root[8..] : root.StartsWith(@"\\?\", StringComparison.Ordinal) ? root[4..] : root;

    private static WorkspaceHandle? Open(WorkspaceGrant? grant)
    {
        if (grant is null)
        {
            return null;
        }

        try
        {
            return WorkspaceHandle.Open(grant, new CryptoRandomSource());
        }
        catch (Exception gone) when (gone is WorkspacePathException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<Sha256Digest> StoreAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        using var content = new MemoryStream(bytes, writable: false);
        return (await blobs.PutAsync(content, cancellationToken).ConfigureAwait(false)).Digest;
    }
}
