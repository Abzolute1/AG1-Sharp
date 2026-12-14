using Ag1.Domain.Preview;

namespace Ag1.Desktop.Presentation.Preview;

/// <summary>What the preview says, to the user in its pane and to the model in its answers (plan revision 167): plain sentences.</summary>
public static class PreviewWords
{
    /// <summary>The answer to a read after the user closed the pane.</summary>
    public const string Closed = "The user closed the preview, so nothing was read. Open the page again if you still need it.";

    /// <summary>The answer to a read before any page was opened.</summary>
    public const string NothingOpen = "Nothing is open in the preview. Open a file of this folder first, such as index.html.";

    /// <summary>The answer to a read while the pane shows another chat's page.</summary>
    public const string OtherChat = "The preview now shows another chat's page, so nothing was read. Open your file again to see it.";

    /// <summary>
    /// The answer to an action whose target names a page other than the one the preview was opened on. It names what was opened, which stays
    /// true after the page has followed a link of its own.
    /// </summary>
    public static string NotShown(string asked, string opened) =>
        $"The preview was opened on {opened}, not {asked}, so nothing was done. Open {asked} first with open, or leave target out to act on the page the preview shows.";

    /// <summary>The answer when the desktop app has no pane to show a page in.</summary>
    public const string NoPane = "The desktop app could not show the preview, so nothing was opened.";

    /// <summary>The words of a refused request's reason, for the requests the model reads.</summary>
    public static string Reason(string reason, string? address) => reason switch
    {
        PreviewReasons.PrivateAddress => $"{address ?? "the address"} is on this computer or its network",
        PreviewReasons.SiteRefused => "the site was not allowed",
        PreviewReasons.NavigationAway => "the preview stays on this folder's files",
        PreviewReasons.NotAllowed => "only https sites can be asked for",
        _ => "refused",
    };

    /// <summary>The one line the pane shows, and the console keeps, after the page tried to go to another site.</summary>
    public static string NavigationRefused(string host) => $"The page tried to open {host}. The preview shows only this folder's files, so it stayed here.";

    /// <summary>The answer when the page did not load.</summary>
    public static string NotLoaded(string why) => $"The page did not load: {why}";

    /// <summary>What the pane's header says while it shows a mockup board (plan revision 177): the folder.</summary>
    public static string BoardHeading(string folder) => folder + "/";

    /// <summary>The answer to a read of a frame the board does not show.</summary>
    public static string NoFrame(string frame, string folder) => $"The board of {folder}/ has no mockup {frame}, so nothing was read. Read the board with text to see its frames.";

    /// <summary>The answer to a read of a mockup the session's mockup board does not show (2026-12-10).</summary>
    public static string NoMockup(string frame) => $"The mockup board has no mockup {frame}, so nothing was read. Read the board with text to see its mockups' names.";

    /// <summary>The answer to a read of a frame whose document is not there to read yet.</summary>
    public static string FrameNotReady(string file) => $"The frame {file} has not loaded yet, so nothing was read. Read it again in a moment.";

    /// <summary>The answer to a read of a frame whose document went while it was read, as when its own script left the page.</summary>
    public static string FrameLeft(string file) =>
        $"The frame {file} left its document while it was read, so nothing came back. The board shows the mockup's file again; read it again.";

    /// <summary>The answer to an action on the board that needs a frame.</summary>
    public static string NeedsFrame(string action) => $"On the board, {action} acts on one mockup: give frame, the mockup's file, such as home.html.";

    /// <summary>The answer when the browser gave no picture (plan revision 183).</summary>
    public const string NoPicture = "The preview could not take a picture of the page. Try again after reload, or read it with text.";

    /// <summary>The answer to an action with a frame while the preview shows a page.</summary>
    public const string NoBoard = "The preview shows a page, not a board, so there is no frame to read. Give no frame, or open the mockups' folder, such as mockups/.";
}
