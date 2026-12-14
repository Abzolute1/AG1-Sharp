using Ag1.Domain.Containment;

namespace Ag1.Contracts.Ipc;

/// <summary>How the owner looks at a mockup board: the surface's offset on screen and its zoom.</summary>
/// <param name="X">Where the surface's origin is drawn, in screen pixels from the board's left edge.</param>
/// <param name="Y">Where the surface's origin is drawn, in screen pixels from the board's top edge.</param>
/// <param name="Zoom">The scale, 1 for 100%.</param>
public sealed record BoardViewBody(double X, double Y, double Zoom);

/// <summary>Where one mockup's frame lies on the board, in the surface's own pixels.</summary>
/// <param name="File">The mockup's file name in the board's folder, such as <c>home.html</c>.</param>
/// <param name="X">The frame's left edge.</param>
/// <param name="Y">The frame's top edge.</param>
/// <param name="Width">The width the owner gave the frame by its edges; null while it keeps the size the mockup was drawn for.</param>
/// <param name="Height">The height the owner gave the frame; null with <paramref name="Width"/>.</param>
public sealed record BoardFrameBody(string File, double X, double Y, double? Width = null, double? Height = null);

/// <summary>Where every frame of a board lies and how the owner looks at it (P9.0b): what the Host keeps for a folder of a workspace.</summary>
/// <param name="Frames">The frames that have a place.</param>
/// <param name="View">The pan and zoom; null before the owner first looked.</param>
public sealed record BoardLayoutBody(IReadOnlyList<BoardFrameBody> Frames, BoardViewBody? View = null);

/// <summary>
/// The bounds of a mockup board (design spec P9.0b, plan revision 177): which files are mockups, and which layouts may be kept. The
/// desktop checks the board's messages by them and the Host checks what it keeps by them, so a layout out of bounds is never stored.
/// </summary>
public static class BoardLayouts
{
    /// <summary>The folder a board shows when none is named.</summary>
    public const string DefaultFolder = "mockups";

    /// <summary>The smallest zoom, 5%.</summary>
    public const double MinZoom = 0.05;

    /// <summary>The largest zoom, 400%.</summary>
    public const double MaxZoom = 4;

    /// <summary>The most frames one board shows and keeps.</summary>
    public const int MostFrames = 200;

    /// <summary>The farthest a frame or the view may lie from the surface's origin, in pixels.</summary>
    public const double Farthest = 1_000_000;

    /// <summary>The narrowest or lowest a frame may be drawn.</summary>
    public const double SmallestSide = 120;

    /// <summary>The widest or tallest a frame may be drawn.</summary>
    public const double LargestSide = 8_000;

    /// <summary>The size a mockup is drawn at when it declares none: a desktop window.</summary>
    public const int DefaultWidth = 1280;

    /// <summary>The height that goes with <see cref="DefaultWidth"/>.</summary>
    public const int DefaultHeight = 800;

    /// <summary>The longest title of a mockup the board shows.</summary>
    public const int LongestTitle = 120;

    private static readonly string[] Extensions = [".html", ".htm", ".svg"];

    /// <summary>
    /// Whether <paramref name="file"/> names a mockup: one file name of the folder, no path, not hidden, valid as a component of a
    /// workspace path, and an HTML or SVG file.
    /// </summary>
    public static bool IsMockupName(string? file) =>
        file is { Length: > 0 and <= WorkspacePath.MaxComponentLength }
        && !file.StartsWith('.')
        && file.IndexOfAny(['/', '\\']) < 0
        && Extensions.Any(extension => file.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        && WorkspacePath.TryParse(file, out WorkspacePath? parsed, out _)
        && parsed.Components.Count == 1;

    /// <summary>Whether <paramref name="zoom"/> is a zoom the board may have.</summary>
    public static bool IsZoom(double zoom) => double.IsFinite(zoom) && zoom >= MinZoom && zoom <= MaxZoom;

    /// <summary>Whether <paramref name="value"/> is a coordinate the board may keep.</summary>
    public static bool IsPlace(double value) => double.IsFinite(value) && Math.Abs(value) <= Farthest;

    /// <summary>Whether <paramref name="value"/> is a side a frame may be drawn with.</summary>
    public static bool IsSide(double value) => double.IsFinite(value) && value >= SmallestSide && value <= LargestSide;

    /// <summary>Why <paramref name="layout"/> may not be kept, in one sentence; null when it may.</summary>
    public static string? Problem(BoardLayoutBody? layout)
    {
        if (layout?.Frames is not { } frames)
        {
            return "The layout has no frames list.";
        }

        if (layout.View is { } view && !(IsPlace(view.X) && IsPlace(view.Y) && IsZoom(view.Zoom)))
        {
            return "The layout's view is out of bounds.";
        }

        if (frames.Count > MostFrames)
        {
            return $"The layout has more than {MostFrames} frames.";
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (BoardFrameBody frame in frames)
        {
            if (frame is null || !IsMockupName(frame.File) || !seen.Add(frame.File))
            {
                return "A frame names no mockup, or one named twice.";
            }

            if (!IsPlace(frame.X) || !IsPlace(frame.Y))
            {
                return "A frame lies out of bounds.";
            }

            if (frame.Width is null != frame.Height is null
                || (frame.Width is { } width && !IsSide(width))
                || (frame.Height is { } height && !IsSide(height)))
            {
                return "A frame's size is out of bounds.";
            }
        }

        return null;
    }

    /// <summary>
    /// What the session's own mockup board (2026-12-10) is called where a folder's board names its folder: <c>.ag1s/mockups/SESSION</c>.
    /// No folder of a workspace can be called this, since a board never shows <c>.ag1s</c>; its frames are its mockups' names with
    /// <c>.html</c>, at <c>/.ag1s/mockups/SESSION/NAME.html</c> on the file server.
    /// </summary>
    public static string MockupsFolderOf(Domain.Ids.SessionId session) => MockupsPrefix + session;

    /// <summary>The session whose mockup board <paramref name="folder"/> names; null for any other folder.</summary>
    public static Domain.Ids.SessionId? MockupsSessionOf(string? folder) =>
        folder is not null && folder.StartsWith(MockupsPrefix, StringComparison.Ordinal) && Domain.Ids.SessionId.TryParse(folder[MockupsPrefix.Length..], out Domain.Ids.SessionId session)
            && string.Equals(session.ToString(), folder[MockupsPrefix.Length..], StringComparison.Ordinal)
            ? session
            : null;

    /// <summary>The file of mockup <paramref name="name"/>'s frame on the session's board: its name with <c>.html</c>.</summary>
    public static string MockupFileOf(string name) => name + MockupExtension;

    /// <summary>The mockup's name of the frame <paramref name="file"/> on the session's board; null when it names none.</summary>
    public static string? MockupNameOf(string? file) =>
        file is not null && file.EndsWith(MockupExtension, StringComparison.Ordinal) && Domain.Preview.MockupLimits.IsName(file[..^MockupExtension.Length])
            ? file[..^MockupExtension.Length]
            : null;

    private const string MockupsPrefix = ".ag1s/mockups/";

    private const string MockupExtension = ".html";

    /// <summary>The folder <paramref name="folder"/> names, its components joined by <c>/</c>; null when it is no folder a board may show.</summary>
    public static string? FolderOf(string? folder)
    {
        string? trimmed = folder?.Replace('\\', '/').Trim('/');
        return WorkspacePath.TryParse(trimmed, out WorkspacePath? parsed, out _)
            && !parsed.Components[0].Equals(".git", StringComparison.OrdinalIgnoreCase)
            && !parsed.Components[0].Equals(".ag1s", StringComparison.OrdinalIgnoreCase)
                ? string.Join('/', parsed.Components)
                : null;
    }
}
