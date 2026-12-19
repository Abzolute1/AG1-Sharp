using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// One row of the session panel's Outputs (row D-P8-118): a file the session made or changed, a picture an answer showed, or a drawing an
/// answer gave, with a small plain glyph for its kind and, when another file has the same name, its folder in the quiet type.
/// </summary>
/// <param name="Body">What the Host listed.</param>
/// <param name="Folder">The file's folder when its name repeats among the outputs; empty otherwise.</param>
public sealed record OutputRow(OutputBody Body, string Folder)
{
    /// <summary>The glyph of a page: a document (Segoe Fluent Icons).</summary>
    public const string PageGlyph = "";

    /// <summary>The glyph of code.</summary>
    public const string CodeGlyph = "";

    /// <summary>The glyph of a picture or a drawing.</summary>
    public const string PictureGlyph = "";

    private static readonly string[] PictureFiles = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".avif", ".svg", ".ico"];
    private static readonly string[] PageFiles = [".html", ".htm", ".md", ".txt", ".csv", ".pdf", ".rtf"];

    /// <summary>What it is called.</summary>
    public string Name => Body.Name;

    /// <summary>The folder with a space before it, for the quiet run after the name; empty when it is not shown.</summary>
    public string FolderShown => Folder.Length == 0 ? string.Empty : "  " + Folder;

    /// <summary>Whether it is a file of the session's folder.</summary>
    public bool IsFile => string.Equals(Body.Kind, OutputKinds.File, StringComparison.Ordinal);

    /// <summary>Whether it opens as a drawing: an answer's SVG code, or a kept SVG picture.</summary>
    public bool IsDrawing => string.Equals(Body.Kind, OutputKinds.Drawing, StringComparison.Ordinal)
        || (string.Equals(Body.Kind, OutputKinds.Picture, StringComparison.Ordinal) && string.Equals(Body.MediaType, "image/svg+xml", StringComparison.Ordinal));

    /// <summary>Whether it is a kept PNG or JPEG picture.</summary>
    public bool IsPicture => string.Equals(Body.Kind, OutputKinds.Picture, StringComparison.Ordinal) && !IsDrawing;

    /// <summary>Its glyph: a picture for pictures, drawings and image files, a page for pages and text, code for the rest.</summary>
    public string Glyph
    {
        get
        {
            if (!IsFile)
            {
                return PictureGlyph;
            }

            string extension = System.IO.Path.GetExtension(Body.Path ?? Body.Name);
            return PictureFiles.Contains(extension, StringComparer.OrdinalIgnoreCase) ? PictureGlyph
                : PageFiles.Contains(extension, StringComparer.OrdinalIgnoreCase) ? PageGlyph
                : CodeGlyph;
        }
    }

    /// <summary>What a screen reader says of it.</summary>
    public string AccessibleName => (IsFile ? "File " : IsDrawing ? "Drawing " : "Picture ") + Body.Name + (Folder.Length == 0 ? string.Empty : ", in " + Folder);

    /// <summary>Its tooltip: a file's path, or its name.</summary>
    public string Tip => Body.Path ?? Body.Name;

    /// <summary>The result of activating this row, with its full relative path.</summary>
    public string OpenTip => (IsFile ? "Preview " : "Open larger · ") + Tip;

    /// <summary>The visible menu button disambiguates files of the same name.</summary>
    public string ActionsName => "More actions for " + Tip;

    /// <summary>
    /// A file's full path when it lies inside <paramref name="workspace"/>, the session's folder; null for a path that leaves it, however it
    /// is written (<c>..</c>, a drive, a rooted path), so that Show in folder and Copy path never name anything outside it.
    /// </summary>
    public static string? FullPathIn(string? workspace, string? path)
    {
        if (workspace is not { Length: > 0 } || path is not { Length: > 0 } || !System.IO.Path.IsPathFullyQualified(workspace) || System.IO.Path.IsPathRooted(path))
        {
            return null;
        }

        try
        {
            string root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(workspace));
            string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, path.Replace('/', System.IO.Path.DirectorySeparatorChar)));
            return full.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : null;
        }
        catch (Exception wrong) when (wrong is ArgumentException or NotSupportedException or System.IO.PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>A kept picture as the transcript shows one, read through <paramref name="reader"/>; null for anything else.</summary>
    public ShownImage? ImageWith(ImageReader? reader) =>
        Body.Digest is { } digest && !IsFile ? new ShownImage(Body.Name, digest, Math.Max(1, Body.Width), Math.Max(1, Body.Height)) { Reader = reader } : null;
}
