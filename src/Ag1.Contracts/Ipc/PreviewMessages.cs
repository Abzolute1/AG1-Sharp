using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The preview of a session's page (design spec P9.0, plan revision 167). The desktop app says it shows previews with
/// <see cref="Attach"/>; a session loaded from then on is offered the <c>preview</c> tool. Each action of the tool reaches the desktop as
/// the event <see cref="Requested"/>, sent to that connection alone, and the desktop answers it with <see cref="Answer"/>, as an approval
/// is shown and answered. A request of the page to an address other than the preview's own is decided by the Host with <see cref="Site"/>.
/// </summary>
public static class PreviewMethods
{
    /// <summary>Owner only: this connection shows previews and answers their actions, until it closes.</summary>
    public const string Attach = "preview.attach";

    /// <summary>Owner only: the answer to one <see cref="Requested"/>.</summary>
    public const string Answer = "preview.answer";

    /// <summary>Owner only: may the page of a session's preview load from this address; the Host may ask the owner first.</summary>
    public const string Site = "preview.site";

    /// <summary>
    /// Owner only: how many mockups a folder of the session's workspace holds, and with <see cref="PreviewBoardBody.Open"/> the address of
    /// its mockup board (P9.0b, plan revision 177), which the desktop opens in its pane without a model.
    /// </summary>
    public const string Board = "preview.board";

    /// <summary>Owner only: keeps where the frames of a board lie and how the owner looks at it, as the board last said.</summary>
    public const string BoardSave = "preview.board.save";

    /// <summary>Event: one action of a session's preview, for the connection that attached as its pane.</summary>
    public const string Requested = "preview.requested";

    /// <summary>The methods only an owner connection may send.</summary>
    public static IReadOnlyList<string> OwnerOnly { get; } = [Attach, Answer, Site, Board, BoardSave];

    /// <summary>The header the pane carries the file server's key in, on every request of its page to the server.</summary>
    public const string KeyHeader = "X-AG1S-Preview";

    /// <summary>Marks the browser's optional icon lookup on this file server. It conveys no permission.</summary>
    public const string DefaultIconHeader = "X-AG1S-Default-Icon";
}

/// <summary>The body of <c>preview.requested</c>: one action for the pane to run.</summary>
/// <param name="RequestId">Names the request in its answer.</param>
/// <param name="SessionId">The session whose page it is.</param>
/// <param name="Action">One of the tool's actions: open, reload, text, tree, console, requests, script.</param>
/// <param name="Location">For <c>open</c>: the address to load, which the Host made or checked.</param>
/// <param name="Origin">For <c>open</c>: the only origin the page may navigate within and load from without asking.</param>
/// <param name="Code">For <c>script</c>: the JavaScript to run.</param>
/// <param name="Name">
/// For <c>open</c>: what the pane's header shows, the file's path or the address. For any other action: the page the model's target named,
/// which must be the page the pane shows; absent without a target.
/// </param>
/// <param name="TimeoutMs">How long the pane has to answer, after which the Host answers the model itself.</param>
/// <param name="Key">
/// For <c>open</c> of a file of the folder: the key the pane adds, in the header <c>X-AG1S-Preview</c>, to each request of its page to the
/// origin, without which the Host's file server serves nothing; nothing else on this computer knows it.
/// </param>
/// <param name="Board">For <c>open</c> of a folder: the folder whose mockup board <paramref name="Location"/> is, such as <c>mockups</c>.</param>
/// <param name="Frame">For <c>text</c>, <c>tree</c>, <c>console</c>, <c>script</c> and <c>picture</c> on a board: the mockup's file, as the model named it.</param>
/// <param name="Full">For <c>picture</c> of a page: the whole page rather than the part in view (plan revision 183).</param>
/// <param name="Version">
/// For <c>mockup</c> (2026-12-10), the action of the <c>mockup</c> tool, which shows the session's mockup board at <paramref name="Location"/>
/// on the mockup <paramref name="Frame"/> names: the version just stored, which the pane waits for before it answers.
/// </param>
public sealed record PreviewRequestBody(string RequestId, SessionId SessionId, string Action, string? Location = null, string? Origin = null, string? Code = null, string? Name = null, int TimeoutMs = 0, string? Key = null, string? Board = null, string? Frame = null, bool Full = false, int Version = 0);

/// <summary>The body of <c>preview.answer</c>.</summary>
/// <param name="RequestId">The request answered.</param>
/// <param name="Text">What the model is shown: the page's words, untrusted. Absent with a refusal.</param>
/// <param name="Refusal">Why nothing could be read, in one plain sentence: the user closed the preview, the page did not load.</param>
/// <param name="Origin">The origin of the page that was read; absent when none was.</param>
/// <param name="Blocked">The page's requests the pane refused since its last answer, which the journal records.</param>
/// <param name="Picture">
/// For <c>picture</c>: the picture the pane took, a PNG or JPEG in base64, at most <see cref="MaxPictureChars"/> characters; the Host
/// decodes it, fits it to the limits of an image sent to a model and stores it (plan revision 183, row D-P8-106).
/// </param>
public sealed record PreviewAnswerBody(string RequestId, string? Text = null, string? Refusal = null, string? Origin = null, IReadOnlyList<PreviewBlockedBody>? Blocked = null, string? Picture = null)
{
    /// <summary>The most characters of base64 a picture may have: 9 MiB of bytes, well inside one frame.</summary>
    public const int MaxPictureChars = 12 * 1024 * 1024;
}

/// <summary>One request of the page the pane refused.</summary>
/// <param name="Method">Its method.</param>
/// <param name="Location">The whole address asked for.</param>
/// <param name="Reason">Why, one of the reasons the journal knows, such as <c>PreviewPrivateAddress</c>.</param>
/// <param name="Address">The network address that was the reason, when one was.</param>
public sealed record PreviewBlockedBody(string Method, string Location, string Reason, string? Address = null);

/// <summary>The answer to <c>preview.answer</c>: whether a request of that id waited for it.</summary>
/// <param name="Accepted">True when the answer was taken.</param>
public sealed record PreviewAnswerResultBody(bool Accepted);

/// <summary>The body of <c>preview.site</c>.</summary>
/// <param name="SessionId">The session whose preview the page is in.</param>
/// <param name="Location">The whole address the page asks for.</param>
public sealed record PreviewSiteBody(SessionId SessionId, string Location);

/// <summary>The answer to <c>preview.site</c>.</summary>
/// <param name="Allowed">Whether the page may load from the address.</param>
/// <param name="Reason">When refused, the reason the journal knows, such as <c>PreviewPrivateAddress</c>.</param>
/// <param name="Address">When refused for where it leads, the network address that was the reason.</param>
public sealed record PreviewSiteResultBody(bool Allowed, string? Reason = null, string? Address = null);

/// <summary>The body of <c>preview.board</c>.</summary>
/// <param name="SessionId">The session whose workspace holds the folder.</param>
/// <param name="Folder">The folder of mockups, relative to the workspace; null for <c>mockups</c>.</param>
/// <param name="Open">True to have the board's address too, which opens the folder as a board; false to count its mockups alone.</param>
/// <param name="Mockups">
/// True for the session's own mockup board (2026-12-10), the mockups of the <c>mockup</c> tool, in the place of a folder's; the answer's
/// folder is then <see cref="BoardLayouts.MockupsFolderOf"/>.
/// </param>
public sealed record PreviewBoardBody(SessionId SessionId, string? Folder = null, bool Open = false, bool Mockups = false);

/// <summary>The answer to <c>preview.board</c>.</summary>
/// <param name="Folder">The folder, its components joined by <c>/</c>.</param>
/// <param name="Count">How many mockups it holds now; 0 when it holds none or is no folder.</param>
/// <param name="Location">With <c>Open</c>: the board's address on the session's file server.</param>
/// <param name="Origin">With <c>Open</c>: the file server's origin.</param>
/// <param name="Key">With <c>Open</c>: the file server's key, which the pane adds to each request.</param>
public sealed record PreviewBoardResultBody(string Folder, int Count, string? Location = null, string? Origin = null, string? Key = null);

/// <summary>The body of <c>preview.board.save</c>.</summary>
/// <param name="SessionId">The session whose workspace holds the folder.</param>
/// <param name="Folder">The folder the board shows.</param>
/// <param name="Layout">Where its frames lie and how it is looked at, checked by <see cref="BoardLayouts.Problem"/>.</param>
public sealed record PreviewBoardSaveBody(SessionId SessionId, string Folder, BoardLayoutBody Layout);
