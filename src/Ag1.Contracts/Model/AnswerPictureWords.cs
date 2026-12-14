using System.Globalization;

namespace Ag1.Contracts.Model;

/// <summary>
/// What is said of a picture an answer names that is not shown (images out of 2026-12-05, row D-P8-110): one quiet sentence each,
/// written by the Host into the answer's record and shown by the desktop where the picture would be, never a broken box.
/// </summary>
public static class AnswerPictureWords
{
    /// <summary>The kinds of picture shown, as a person reads them.</summary>
    public const string Kinds = "PNG, JPEG, GIF, WebP, BMP or SVG";

    /// <summary>The largest file taken as a picture: the same 20 MB as an attached image.</summary>
    public const long MaxFileBytes = ImageLimits.MaxSourceBytes;

    /// <summary>The largest SVG drawing taken: what the desktop's cleaner reads.</summary>
    public const int MaxSvgBytes = 256 * 1024;

    /// <summary>A web address: never fetched, since a picture's address can carry data out.</summary>
    public const string Web = "Pictures from the web are not loaded, so this one is shown as its link.";

    /// <summary>A file outside the session's folder.</summary>
    public const string Outside = "This picture is not shown: its file is outside this session's folder.";

    /// <summary>No file where the answer says.</summary>
    public const string Missing = "This picture is not shown: there is no such file in this session's folder.";

    /// <summary>A file that is not a picture of a kind shown.</summary>
    public const string NotImage = "This picture is not shown: its file is not a " + Kinds + " image.";

    /// <summary>A file that says it is a picture and cannot be read as one.</summary>
    public const string Unreadable = "This picture is not shown: its file could not be read as an image.";

    /// <summary>The session's folder is not granted any more.</summary>
    public const string NoFolder = "This picture is not shown: this session's folder is not granted any more.";

    /// <summary>A picture the desktop finds in an answer the Host kept nothing for, as an answer from before pictures were kept.</summary>
    public const string NotKept = "This picture was not kept with the answer, so it is not shown.";

    /// <summary>An embedded picture whose address is not base64 of a picture.</summary>
    public const string BadData = "This picture is not shown: its embedded data could not be read.";

    /// <summary>More pictures than an answer shows.</summary>
    public static string TooMany => string.Create(CultureInfo.InvariantCulture, $"This picture is not shown: an answer shows at most {AnswerPictures.MostPerAnswer} pictures.");

    /// <summary>A file larger than a picture may be.</summary>
    public static string TooLarge => string.Create(CultureInfo.InvariantCulture, $"This picture is not shown: its file is larger than {MaxFileBytes >> 20} MB.");

    /// <summary>An SVG drawing larger than the desktop draws.</summary>
    public static string SvgTooLarge => string.Create(CultureInfo.InvariantCulture, $"This drawing is not shown: its file is larger than {MaxSvgBytes >> 10} KB.");

    /// <summary>An embedded picture larger than an answer carries.</summary>
    public static string DataTooLarge => string.Create(CultureInfo.InvariantCulture, $"This picture is not shown: its embedded data is longer than {AnswerPictures.MaxDataAddress >> 10} KB.");

    /// <summary>What the command line prints for a picture an answer names: one line naming its file.</summary>
    public static string Cli(string caption, string target)
    {
        ArgumentNullException.ThrowIfNull(caption);
        ArgumentNullException.ThrowIfNull(target);
        string named = AnswerPictures.IsData(target) ? "an embedded picture" : target;
        string said = caption.Length > 0 ? $"{caption}: " : string.Empty;
        return AnswerPictures.IsWeb(target)
            ? $"[picture {said}{named} (web pictures are not loaded)]"
            : $"[picture {said}{named}]";
    }
}
