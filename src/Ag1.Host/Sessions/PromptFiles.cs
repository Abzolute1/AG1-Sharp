using System.Text;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Journal;
using Ag1.Security.Windows.Paths;
using Ag1.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.Host.Sessions;

/// <summary>
/// Files attached to a prompt (2026-12-03). Each is a file in the session's folder, read through the workspace's own handle, which never
/// follows a link out of it; for a chat with no folder, a file the owner picked anywhere on this PC is first copied into the chat's
/// folder, under <c>attachments\&lt;session&gt;\</c>, through the same handle, at most <see cref="MaxCopyBytes"/>. Each is placed in the
/// prompt as <c>read</c> would return it (the same reader, the same rendering, the same budget), in a block the Kernel puts in the
/// envelope of a <c>read</c> result; the prompt the turn journals holds them, so a replay is exact. An image goes to the blob store instead,
/// named by a line at the end of the prompt (images of 2026-12-04); a file that is neither text nor an image is refused in words.
/// </summary>
internal sealed class PromptFiles(Func<WorkspaceId, CancellationToken, ValueTask<WorkspaceGrant?>> grants, JournalReader reader, string home)
{
    /// <summary>The most files one message takes.</summary>
    public const int MaxFiles = 8;

    /// <summary>The most bytes of a file copied in from elsewhere for a chat with no folder.</summary>
    public const long MaxCopyBytes = 1L << 20;

    /// <summary>The most characters every attached file together adds to a message.</summary>
    public const int MaxChars = 200_000;

    /// <summary>Where a chat's copied files go, under its folder.</summary>
    public const string Folder = "attachments";


    /// <summary>
    /// <paramref name="prompt"/> with <paramref name="files"/> attached, or as it is with none. <paramref name="owner"/> says whether the
    /// connection is the owner's, which alone may attach a file from outside the session's folder.
    /// </summary>
    /// <exception cref="Ag1Exception">A file is refused: too many, not text, too large, outside the folder, or missing; nothing was sent.</exception>
    public async Task<string> PromptAsync(bool owner, SessionId session, string prompt, IReadOnlyList<string>? files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        if (files is not { Count: > 0 })
        {
            return prompt;
        }

        if (files.Count > MaxFiles)
        {
            throw new MalformedValueException(ErrorCodes.TextMalformed, $"A message takes at most {MaxFiles} attached files.");
        }

        WorkspaceGrant grant = await GrantAsync(session, cancellationToken).ConfigureAwait(false);
        bool chat = string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(grant.RootPath)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(home)), StringComparison.OrdinalIgnoreCase);
        using WorkspaceHandle workspace = WorkspaceHandle.Open(grant, new CryptoRandomSource());
        var text = new StringBuilder(prompt);
        var images = new List<string>();
        foreach (string file in files)
        {
            // An image goes to the blob store and is named by one line at the end (images of 2026-12-04); any other file is text.
            if (await ImageLineAsync(workspace, owner, session, file, images.Count, cancellationToken).ConfigureAwait(false) is { } image)
            {
                images.Add(image);
                continue;
            }

            string path = Path.IsPathFullyQualified(file) ? await CopyAsync(workspace, owner, chat, session, file, cancellationToken).ConfigureAwait(false) : Normal(file);
            text.Append(text.Length == prompt.Length ? "\n\n" + AttachedFileBlocks.Lead : string.Empty);
            text.Append("\n\n").Append(AttachedFileBlocks.Block(path, await ReadAsync(workspace, path, cancellationToken).ConfigureAwait(false)));
            if (text.Length - prompt.Length > MaxChars)
            {
                throw new Ag1Exception(ErrorCodes.PreconditionViolated, $"The attached files are more than a message takes ({MaxChars / 1000}K characters together). Attach fewer, or ask the model to read the rest.");
            }
        }

        if (images.Count > 0)
        {
            text.Append('\n').AppendJoin(string.Empty, images.Select(static line => "\n" + line));
        }

        return text.ToString();
    }

    /// <summary>The blob store images are kept in (images of 2026-12-04); without one an image is refused as a file that is not text.</summary>
    public Images.PromptImages? Images { get; init; }

    /// <summary>
    /// The name of a session's model when the Host knows it cannot see images (images of 2026-12-04); null when it can or is not known.
    /// </summary>
    public Func<SessionId, string?>? Blind { get; init; }

    /// <summary>
    /// The prompt line of <paramref name="file"/> when it is an image, stored; null when it is not one. A file outside the session's folder
    /// is read where it is, by the owner's window alone, since an image is kept in the blob store and never copied into the folder.
    /// </summary>
    private async Task<string?> ImageLineAsync(WorkspaceHandle workspace, bool owner, SessionId session, string file, int before, CancellationToken cancellationToken)
    {
        if (Images is not { } images)
        {
            return null;
        }

        bool outside = Path.IsPathFullyQualified(file);
        if (outside && (!owner || file.StartsWith(@"\\", StringComparison.Ordinal) || !File.Exists(file)))
        {
            return null;
        }

        using FileStream? open = TryOpen(workspace, file, outside);
        if (open is null)
        {
            return null;
        }

        if (!await Ag1.Host.Images.PromptImages.IsImageAsync(open, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        if (before >= Contracts.Model.ImageLimits.MaxPerMessage)
        {
            throw new Ag1Exception(ErrorCodes.PreconditionViolated, Contracts.Model.ImageWords.TooMany);
        }

        if (Blind?.Invoke(session) is { } model)
        {
            throw new Ag1Exception(ErrorCodes.PreconditionViolated, Contracts.Model.ImageWords.CannotSee(model));
        }

        return await images.LineAsync(open, Path.GetFileName(file), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The file <paramref name="file"/>, opened to read; null when it cannot be.</summary>
    private static FileStream? TryOpen(WorkspaceHandle workspace, string file, bool outside)
    {
        try
        {
            return outside ? new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete) : workspace.OpenRead(Normal(file));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or WorkspacePathException)
        {
            return null;
        }
    }

    /// <summary>The data <c>read</c> would return for <paramref name="path"/>, as JSON: its first lines within the read tool's budget.</summary>
    private static async Task<string> ReadAsync(WorkspaceHandle workspace, string path, CancellationToken cancellationToken)
    {
        (ReadData? data, string digest, long bytes) result;
        try
        {
            FileStream file = workspace.OpenRead(path);
            await using (file.ConfigureAwait(false))
            {
                result = await TextFileReader.ReadAsync(file, path, 1, ToolLimits.ReadLines, ToolLimits.LargeResultBytes, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (WorkspacePathException refused)
        {
            throw new Ag1Exception(refused.Code, $"'{path}' cannot be attached: {refused.Message}", refused);
        }

        if (result.data is not { } data)
        {
            throw new Ag1Exception(ErrorCodes.FileNotText, $"'{path}' is neither a text file nor a PNG, JPEG, GIF, WebP or BMP image, so it cannot be attached.");
        }

        return ToolJson.WriteData(data).GetRawText();
    }

    /// <summary>
    /// Copies a file the owner picked into a chat's own folder, at most <see cref="MaxCopyBytes"/>, under a name not taken yet, written
    /// through the workspace's handle; the path it has there.
    /// </summary>
    private static async Task<string> CopyAsync(WorkspaceHandle workspace, bool owner, bool chat, SessionId session, string source, CancellationToken cancellationToken)
    {
        if (!chat)
        {
            throw new Ag1Exception(ErrorCodes.PreconditionViolated, $"'{Path.GetFileName(source)}' is outside this session's folder. Attach files from inside the folder, or copy the file there first.");
        }

        if (!owner)
        {
            throw new Ag1Exception(ErrorCodes.RoleNotPermitted, "Only the owner's window attaches a file from elsewhere on this PC.");
        }

        if (source.StartsWith(@"\\?\", StringComparison.Ordinal) || source.StartsWith(@"\\.\", StringComparison.Ordinal) || !File.Exists(source))
        {
            throw new Ag1Exception(ErrorCodes.EntityNotFound, $"There is no file '{source}' to attach.");
        }

        byte[] content;
        FileStream file = new(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await using (file.ConfigureAwait(false))
        {
            if (file.Length > MaxCopyBytes)
            {
                throw new Ag1Exception(ErrorCodes.PreconditionViolated, $"'{Path.GetFileName(source)}' is larger than {MaxCopyBytes >> 20} MB, the most a chat takes as an attached file.");
            }

            content = new byte[file.Length];
            await file.ReadExactlyAsync(content, cancellationToken).ConfigureAwait(false);
        }

        string folder = $"{Folder}/{session}";
        workspace.CreateDirectory(folder);
        string name = Path.GetFileNameWithoutExtension(source), extension = Path.GetExtension(source);
        for (int number = 1; number <= 50; number++)
        {
            string path = $"{folder}/{name}{(number == 1 ? string.Empty : $" ({number})")}{extension}";
            try
            {
                workspace.WriteAtomic(path, content, expected: null);
                return path;
            }
            catch (WorkspacePathException taken) when (taken.Code == ErrorCodes.PathCasMismatch)
            {
                // A file of that name is there already: the next number.
            }
        }

        throw new Ag1Exception(ErrorCodes.PreconditionViolated, $"Too many files named '{Path.GetFileName(source)}' are attached to this chat already.");
    }

    private async Task<WorkspaceGrant> GrantAsync(SessionId session, CancellationToken cancellationToken)
    {
        Journal.Rows.SessionRow row = await reader.FindSessionAsync(session, cancellationToken).ConfigureAwait(false)
            ?? throw new Ag1Exception(ErrorCodes.EntityNotFound, $"Session {session} does not exist.");
        return await grants(row.WorkspaceId, cancellationToken).ConfigureAwait(false)
            ?? throw new Ag1Exception(ErrorCodes.PreconditionViolated, "This session's folder is not granted any more, so no file can be attached.");
    }

    /// <summary>A path inside the folder as <c>read</c> names it: forward slashes.</summary>
    private static string Normal(string path) => path.Replace('\\', '/');
}
