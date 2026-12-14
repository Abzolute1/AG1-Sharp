namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A picture an answer shows, as the transcript draws it where the answer names it (images out of 2026-12-05, row D-P8-110): the
/// picture the Host kept, a quiet placeholder of its caption while the answer still arrives, or the one sentence that says why it is
/// not shown. Never a broken box.
/// </summary>
/// <param name="Caption">Its caption as the answer wrote it; empty when it has none.</param>
/// <param name="Target">Its address as the answer wrote it.</param>
/// <param name="Image">The kept picture, read from the Host; null while it arrives or when it is not shown.</param>
/// <param name="Drawing">Whether the kept picture is an SVG drawing, which is read as its text and drawn through the safe cleaner.</param>
/// <param name="Problem">Why it is not shown, in one sentence; null when it is shown or still arrives.</param>
public sealed record AnswerPicture(string Caption, string Target, ShownImage? Image = null, bool Drawing = false, string? Problem = null)
{
    /// <summary>The widest a picture in an answer is drawn: the column's width decides the rest.</summary>
    public const double MaxWidth = 640;

    /// <summary>The tallest a picture in an answer is drawn.</summary>
    public const double MaxHeight = 480;

    /// <summary>Whether the answer still arrives, so the picture is not kept yet: its caption stands in its place.</summary>
    public bool Waiting => Image is null && Problem is null;

    /// <summary>Whether its address is on the web: its link is shown, with the line that says web pictures are not loaded.</summary>
    public bool IsWeb => Contracts.Model.AnswerPictures.IsWeb(Target);

    /// <summary>What it is called: its caption, else its file's name, else "Picture".</summary>
    public string Name
    {
        get
        {
            if (Caption.Trim() is { Length: > 0 } caption)
            {
                return caption;
            }

            if (Contracts.Model.AnswerPictures.IsData(Target) || Target.Length == 0)
            {
                return "Picture";
            }

            string name = Target.Replace('\\', '/');
            int slash = name.LastIndexOf('/');
            return slash >= 0 && slash < name.Length - 1 ? name[(slash + 1)..] : name;
        }
    }

    /// <summary>The box it is drawn in: its size scaled down, never up, to fit <see cref="MaxWidth"/> by <see cref="MaxHeight"/>.</summary>
    public (double Width, double Height) Box => Image is { } image ? ShownImage.Fit(image.Width, image.Height, MaxWidth, MaxHeight) : (0, 0);
}
