using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Host.Egress;
using Ag1.Host.Pipes;
using Ag1.Host.Sessions;

namespace Ag1.Host.Preview;

/// <summary>
/// The preview's methods (design spec P9.0, plan revision 167): a desktop attaches as the pane, answers the actions it is sent, and
/// asks about the addresses its page reaches for; and each session loaded while a pane is attached is given its preview.
/// </summary>
internal sealed class PreviewRequests : IAsyncDisposable
{
    private readonly PreviewServers _servers;
    private readonly PreviewSiteMemory _memory;
    private readonly IEgressResolver _resolver;
    private readonly IIdSource _ids;
    private readonly TimeProvider _time;
    private PreviewSites? _sites;

    public PreviewRequests(PreviewBroker broker, PreviewServers servers, string dataDirectory, IEgressResolver resolver, IIdSource ids, TimeProvider time)
    {
        Broker = broker;
        _servers = servers;
        _memory = new PreviewSiteMemory(dataDirectory);
        _resolver = resolver;
        _ids = ids;
        _time = time;
    }

    /// <summary>The way to the panes.</summary>
    public PreviewBroker Broker { get; }

    /// <summary>The file servers of the folders previewed.</summary>
    public PreviewServers Servers => _servers;

    /// <summary>Whether <paramref name="method"/> is one of the preview's.</summary>
    public static bool Handles(string method) => method is PreviewMethods.Attach or PreviewMethods.Answer or PreviewMethods.Site or PreviewMethods.Board or PreviewMethods.BoardSave;

    /// <summary>Gives the site decisions the sessions, whose levels, taint and approvers they read; returns this.</summary>
    public PreviewRequests Bind(SessionDirectory sessions, IJournalReader reader)
    {
        _sites = new PreviewSites(sessions, reader, _resolver, _memory, _ids, _time);
        return this;
    }

    /// <summary>The preview of <paramref name="session"/>, when a desktop app shows previews now; null otherwise, and then it is not offered.</summary>
    public IPreview? For(SessionId session) => Broker.HasPane
        ? new SessionPreview(Broker, _servers, session) { Blobs = Blobs, Blind = Blind is { } blind ? () => blind(session) : null }
        : null;

    /// <summary>Where the preview's pictures are kept (row D-P8-106); without it the preview takes none.</summary>
    public IBlobStore? Blobs { get; set; }

    /// <summary>The name of a session's model when the Host knows it cannot see images, which is then refused a picture.</summary>
    public Func<SessionId, string?>? Blind { get; set; }

    /// <summary>Answers one of the methods of <see cref="Handles"/>; the router has checked the connection is the owner's.</summary>
    public async Task<JsonElement> DispatchAsync(ClientConnection from, string method, Envelope request, CancellationToken cancellationToken)
    {
        switch (method)
        {
            case PreviewMethods.Attach:
                Broker.Attach(from);
                return IpcBody.Encode(new EmptyBody());
            case PreviewMethods.Answer:
                return IpcBody.Encode(new PreviewAnswerResultBody(Broker.TryAnswer(from, IpcBody.Decode<PreviewAnswerBody>(request.Body))));
            case PreviewMethods.Board:
                return IpcBody.Encode(await BoardAsync(IpcBody.Decode<PreviewBoardBody>(request.Body), cancellationToken).ConfigureAwait(false));
            case PreviewMethods.BoardSave:
                PreviewBoardSaveBody save = IpcBody.Decode<PreviewBoardSaveBody>(request.Body);
                WorkspaceFileServer kept = await _servers.ForAsync(save.SessionId, cancellationToken).ConfigureAwait(false);
                if (BoardLayouts.MockupsSessionOf(save.Folder) is { } owner)
                {
                    // The session's own board of mockups (2026-12-10): only its own session keeps its layout.
                    (owner == save.SessionId && kept.Sessions is { } sessions ? sessions : throw new Ag1Exception(ErrorCodes.PreviewRefused, "That chat's mockups are not open as a board.")).Save(owner, save.Layout);
                }
                else
                {
                    kept.Boards.Save(FolderOf(save.Folder), save.Layout);
                }

                return IpcBody.Encode(new EmptyBody());
            default:
                PreviewSites sites = _sites ?? throw new Ag1Exception(ErrorCodes.MethodUnavailable, "This Host decides no preview's sites.");
                return IpcBody.Encode(await sites.DecideAsync(IpcBody.Decode<PreviewSiteBody>(request.Body), cancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>A connection closed.</summary>
    public void Detach(ClientConnection connection) => Broker.Detach(connection);

    /// <summary>
    /// How many mockups a folder of the session's workspace holds, and when asked, its board's address, which opens it as a board (P9.0b,
    /// plan revision 177): the owner opens the board without a model.
    /// </summary>
    private async Task<PreviewBoardResultBody> BoardAsync(PreviewBoardBody asked, CancellationToken cancellationToken)
    {
        if (asked.Mockups)
        {
            return await MockupsAsync(asked, cancellationToken).ConfigureAwait(false);
        }

        string folder = FolderOf(asked.Folder ?? BoardLayouts.DefaultFolder);
        WorkspaceFileServer server = await _servers.ForAsync(asked.SessionId, cancellationToken).ConfigureAwait(false);
        int count = server.Boards.Count(folder);
        if (!asked.Open)
        {
            return new PreviewBoardResultBody(folder, count);
        }

        if (!server.Boards.Open(folder))
        {
            throw new Ag1Exception(ErrorCodes.PreviewRefused, $"There is no folder {folder} in this chat's folder, so there is no board to open.");
        }

        return new PreviewBoardResultBody(folder, count, server.BoardOf(folder), server.Origin, server.Key);
    }

    /// <summary>
    /// How many mockups the session's own board holds (2026-12-10), and when asked, its address, which opens it: the owner opens it without
    /// a model, from a mockup's card in the conversation.
    /// </summary>
    private async Task<PreviewBoardResultBody> MockupsAsync(PreviewBoardBody asked, CancellationToken cancellationToken)
    {
        string folder = BoardLayouts.MockupsFolderOf(asked.SessionId);
        int count = _servers.Mockups?.List(asked.SessionId).Count ?? 0;
        if (!asked.Open)
        {
            return new PreviewBoardResultBody(folder, count);
        }

        WorkspaceFileServer server = await _servers.ForAsync(asked.SessionId, cancellationToken).ConfigureAwait(false);
        if (count == 0 || server.Sessions is not { } sessions)
        {
            throw new Ag1Exception(ErrorCodes.PreviewRefused, "This chat has no mockups yet, so there is no board of them to open.");
        }

        sessions.Open(asked.SessionId);
        return new PreviewBoardResultBody(folder, count, server.MockupsOf(asked.SessionId), server.Origin, server.Key);
    }

    private static string FolderOf(string folder) =>
        BoardLayouts.FolderOf(folder) ?? throw new Ag1Exception(ErrorCodes.ToolArgumentsInvalid, "A board shows a folder of the workspace, such as mockups.");

    /// <summary>Stops the file servers.</summary>
    public ValueTask DisposeAsync() => _servers.DisposeAsync();
}
