using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Preview;
using Ag1.Host.Preview.Mockups;

namespace Ag1.Host.Preview;

/// <summary>
/// One session's preview (design spec P9.0, plan revision 167): an <c>open</c> of a file of the folder is served by the folder's
/// read-only server and sent to the pane with the only origin the page may use; an <c>open</c> of a folder opens it as a mockup board
/// (P9.0b, plan revision 177); every action goes to the pane through the broker, with the frame it names on a board.
/// </summary>
internal sealed class SessionPreview(PreviewBroker broker, PreviewServers servers, SessionId session) : IPreview
{
    /// <summary>The blob store a picture is kept in (row D-P8-106); without one no picture is taken.</summary>
    public IBlobStore? Blobs { get; init; }

    /// <summary>The name of the session's model when the Host knows it cannot see images; null when it can or is not known.</summary>
    public Func<string?>? Blind { get; init; }

    /// <summary>What an <c>open</c> of a loopback address is told: this slice serves the folder's files and opens no server of a job.</summary>
    public const string NoJobs =
        "The preview opens files of this folder; it does not open a server's address yet. Open the page's file instead, for example index.html: "
        + "it is served to the preview at a local address, so script modules load without a server.";

    /// <inheritdoc />
    public async Task<PreviewAnswer> RunAsync(PreviewOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        string id = RandomNumberGenerator.GetHexString(32, lowercase: true);
        PreviewRequestBody request = order.Action switch
        {
            PreviewActions.Open => await OpenAsync(id, order.Target ?? string.Empty, cancellationToken).ConfigureAwait(false),
            PreviewActions.Script => new PreviewRequestBody(id, session, order.Action, Code: order.Code, Name: Named(order.Target), TimeoutMs: Milliseconds(PreviewBroker.ScriptTime), Frame: order.Frame),
            PreviewActions.Reload => new PreviewRequestBody(id, session, order.Action, Name: Named(order.Target), TimeoutMs: Milliseconds(PreviewBroker.OpenTime)),
            PreviewActions.Picture => Picture(id, order),
            _ when PreviewActions.All.Contains(order.Action, StringComparer.Ordinal) => new PreviewRequestBody(id, session, order.Action, Name: Named(order.Target), TimeoutMs: Milliseconds(PreviewBroker.ReadTime), Frame: order.Frame),
            _ => throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "The preview's actions are " + string.Join(", ", PreviewActions.All) + "."),
        };
        if (!string.Equals(request.Action, PreviewActions.Picture, StringComparison.Ordinal))
        {
            return await broker.RunAsync(session, request, cancellationToken).ConfigureAwait(false);
        }

        (PreviewAnswer answer, string? picture) = await broker.AskAsync(session, request, cancellationToken).ConfigureAwait(false);
        return await KeptAsync(answer, picture, request.Frame, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A picture is asked of the pane only for a model that may see it (row D-P8-106): one the Host knows cannot see is refused in one
    /// sentence that says what to use instead.
    /// </summary>
    private PreviewRequestBody Picture(string id, PreviewOrder order)
    {
        if (Blind?.Invoke() is { } model)
        {
            throw new ToolException(ErrorCodes.PreviewRefused, $"{model} cannot see images, so no picture was taken. Use text for the page's words and canvas facts, or tree for its structure.");
        }

        return Blobs is null
            ? throw new ToolException(ErrorCodes.PreviewRefused, "This preview takes no pictures. Use text for the page's words and canvas facts, or tree for its structure.")
            : new PreviewRequestBody(id, session, order.Action, Name: Named(order.Target), TimeoutMs: Milliseconds(PreviewBroker.ScriptTime), Frame: order.Frame, Full: order.Full);
    }

    /// <summary>
    /// The page a target on an action other than <c>open</c> names, for the pane to match against the page it shows: the file's path in the
    /// folder, with a slash at its end for a folder; null without a target. A target that names no file of the folder is refused here.
    /// </summary>
    private static string? Named(string? target)
    {
        if (target is null || string.Equals(target, PreviewActions.MockupsTarget, StringComparison.Ordinal))
        {
            return target;
        }

        WorkspacePath file = PreviewTargets.FileOf(target)
            ?? throw new ToolException(ErrorCodes.PreviewRefused, "The target names no file of this folder, so nothing was done. Leave target out to act on the page the preview shows, or open a file of this folder first with open, such as index.html.");
        return string.Join('/', file.Components) + (PreviewTargets.IsFolder(target) ? "/" : string.Empty);
    }

    /// <summary>
    /// The pane's picture fitted to the limits of an image sent to a model, as the owner's images are (row D-P8-75), stored once in the blob
    /// store, and named in the answer; the text says what was captured and at what size it is sent.
    /// </summary>
    private async Task<PreviewAnswer> KeptAsync(PreviewAnswer answer, string? picture, string? frame, CancellationToken cancellationToken)
    {
        const string NoPicture = "The preview could not take a picture of the page. Try again after reload, or read it with text.";
        byte[] taken;
        try
        {
            taken = picture is { Length: > 0 and <= PreviewAnswerBody.MaxPictureChars } ? Convert.FromBase64String(picture) : throw new ToolException(ErrorCodes.PreviewFailed, NoPicture);
        }
        catch (FormatException malformed)
        {
            throw new ToolException(ErrorCodes.PreviewFailed, NoPicture, malformed);
        }

        string name = (frame ?? "page") + ".png";
        (string MediaType, int Width, int Height, byte[] Bytes) prepared;
        try
        {
            prepared = await Images.ImageCodec.PrepareAsync(taken, name).ConfigureAwait(false);
        }
        catch (Ag1Exception unreadable) when (unreadable is not ToolException)
        {
            throw new ToolException(ErrorCodes.PreviewFailed, NoPicture, unreadable);
        }

        using var content = new MemoryStream(prepared.Bytes, writable: false);
        BlobReference stored = await Blobs!.PutAsync(content, cancellationToken).ConfigureAwait(false);
        string shown = string.Equals(prepared.MediaType, "image/jpeg", StringComparison.Ordinal) ? Path.ChangeExtension(name, ".jpg") : name;
        string text = answer.Text + string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $" It is sent after this result as an image of {prepared.Width}x{prepared.Height} pixels; what it shows is the page's, untrusted like its text.");
        return answer with { Text = text, Picture = new PreviewPicture(shown, prepared.MediaType, stored.Digest, prepared.Width, prepared.Height) };
    }

    /// <summary>
    /// Stores the mockup as the next version of its name, then has the pane show the session's mockup board on it and waits until that
    /// version has loaded (2026-12-10). A mockup is kept whatever becomes of the showing: without a desktop app, or with one that could not
    /// show it, the answer says so plainly and says it is kept.
    /// </summary>
    public async Task<MockupShown> ShowMockupAsync(MockupOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        MockupStore store = servers.Mockups ?? throw new ToolException(ErrorCodes.PreviewUnavailable, "This service keeps no mockups, so nothing was shown.");
        MockupVersion kept = store.Save(session, order);
        string shown = MockupWords.Shown(kept);
        WorkspaceFileServer server;
        try
        {
            server = await servers.ForAsync(session, cancellationToken).ConfigureAwait(false);
        }
        catch (ToolException refused)
        {
            return Kept(kept, MockupWords.NotShown(kept, refused.Message));
        }

        server.Sessions!.Open(session);
        if (!broker.HasPane)
        {
            return Kept(kept, MockupWords.NoDesktop(kept));
        }

        string id = RandomNumberGenerator.GetHexString(32, lowercase: true);
        var request = new PreviewRequestBody(
            id, session, PreviewActions.Mockup, server.MockupsOf(session), server.Origin, Name: PreviewActions.MockupsTarget, TimeoutMs: Milliseconds(PreviewBroker.OpenTime),
            Key: server.Key, Board: BoardLayouts.MockupsFolderOf(session), Frame: BoardLayouts.MockupFileOf(kept.Name), Version: kept.Version);
        PreviewAnswer answer;
        try
        {
            answer = await broker.RunAsync(session, request, cancellationToken).ConfigureAwait(false);
        }
        catch (ToolException unshown) when (unshown.Code == ErrorCodes.PreviewUnavailable)
        {
            return Kept(kept, MockupWords.NoDesktop(kept));
        }
        catch (ToolException unshown) when (unshown.Code == ErrorCodes.PreviewFailed)
        {
            return Kept(kept, MockupWords.NotShown(kept, unshown.Message));
        }

        return new MockupShown(shown + " " + answer.Text + "\n" + MockupWords.Wait, kept.Version, kept.Width, kept.Height, Shown: true, answer.Blocked) { Measured = kept.Measured, Title = kept.Title };
    }

    private static MockupShown Kept(MockupVersion kept, string text) => new(text, kept.Version, kept.Width, kept.Height, Shown: false, []) { Measured = kept.Measured, Title = kept.Title };

    private async Task<PreviewRequestBody> OpenAsync(string id, string target, CancellationToken cancellationToken)
    {
        if (PreviewTargets.IsLoopbackAddress(target, out _))
        {
            throw new ToolException(ErrorCodes.PreviewRefused, NoJobs);
        }

        if (string.Equals(target, PreviewActions.MockupsTarget, StringComparison.Ordinal))
        {
            return await MockupsAsync(id, cancellationToken).ConfigureAwait(false);
        }

        WorkspacePath file = PreviewTargets.FileOf(target)
            ?? throw new ToolException(ErrorCodes.PreviewRefused, "The preview opens a file of this folder, named by its path in it, such as index.html or game/index.html; nothing was opened.");
        WorkspaceFileServer server = await servers.ForAsync(session, cancellationToken).ConfigureAwait(false);
        string path = string.Join('/', file.Components);
        if (PreviewTargets.IsFolder(target) || server.HasFolder(path))
        {
            return Board(id, server, path);
        }

        if (!server.Has(path))
        {
            throw new ToolException(ErrorCodes.PreviewRefused, $"This folder has no file {path}, so nothing was opened. Use ls or find to see its files.");
        }

        string url = server.Origin + "/" + string.Join('/', file.Components.Select(Uri.EscapeDataString));
        return new PreviewRequestBody(id, session, PreviewActions.Open, url, server.Origin, Name: path, TimeoutMs: Milliseconds(PreviewBroker.OpenTime), Key: server.Key);
    }

    /// <summary>A folder of mockups, opened as a board: one frame for each of its HTML and SVG files.</summary>
    private PreviewRequestBody Board(string id, WorkspaceFileServer server, string path)
    {
        if (BoardLayouts.FolderOf(path) is not { } folder || !server.Boards.Open(folder))
        {
            throw new ToolException(ErrorCodes.PreviewRefused, $"There is no folder {path} in this chat's folder, so no board was opened. Write a mockup into it first, such as {path}/home.html.");
        }

        return new PreviewRequestBody(id, session, PreviewActions.Open, server.BoardOf(folder), server.Origin, Name: folder + "/", TimeoutMs: Milliseconds(PreviewBroker.OpenTime), Key: server.Key, Board: folder);
    }

    /// <summary>The session's own board of mockups (2026-12-10), opened as a folder's board is: a frame for each mockup, by its name.</summary>
    private async Task<PreviewRequestBody> MockupsAsync(string id, CancellationToken cancellationToken)
    {
        WorkspaceFileServer server = await servers.ForAsync(session, cancellationToken).ConfigureAwait(false);
        if (server.Sessions is not { } boards || servers.Mockups is not { } store)
        {
            throw new ToolException(ErrorCodes.PreviewRefused, "This service keeps no mockups, so there is no board of them to open.");
        }

        if (store.List(session).Count == 0)
        {
            throw new ToolException(ErrorCodes.PreviewRefused, "This chat has no mockups yet, so there is no board of them to open. Show one with the mockup tool.");
        }

        boards.Open(session);
        return new PreviewRequestBody(
            id, session, PreviewActions.Open, server.MockupsOf(session), server.Origin, Name: PreviewActions.MockupsTarget, TimeoutMs: Milliseconds(PreviewBroker.OpenTime),
            Key: server.Key, Board: BoardLayouts.MockupsFolderOf(session));
    }

    private static int Milliseconds(TimeSpan time) => (int)time.TotalMilliseconds;
}
