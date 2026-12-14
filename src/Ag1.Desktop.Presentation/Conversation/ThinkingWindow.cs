using System.Text;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The window of the newest reasoning while the model thinks (row D-P8-123; the owner, 2026-12-05: "the thinking area needs to consist of
/// 4-5 whole lines with line 6 being faded and not scrolling"): five whole wrapped lines of the newest words, the newest at the bottom, and
/// above them the next older line under a fade; before there are five, as many lines as there are. Text is only ever added to a stable
/// paragraph: the view lays out a tail of the reasoning that starts where a laid-out line starts, so that its lines wrap exactly as they
/// did, and drops whole lines from its top once there are more than it needs; a new line moves the others up by one line. This is the
/// arithmetic of it, apart from the view so that it is tested on its own.
/// </summary>
public static class ThinkingWindow
{
    /// <summary>The whole lines of the newest words.</summary>
    public const int Whole = 5;

    /// <summary>The lines shown once the reasoning is longer than <see cref="Whole"/>: the whole ones and the faded one.</summary>
    public const int Shown = Whole + 1;

    /// <summary>The lines kept laid out when the view drops lines from its top: the window and one line above it.</summary>
    public const int Kept = Shown + 1;

    /// <summary>The most lines the view lays out before it drops those above <see cref="Kept"/>.</summary>
    public const int MostLaidOut = (2 * Shown) + 2;

    /// <summary>The edge whose line fades: the one place that says which (the owner's "line 6" read as the oldest line, at the top).</summary>
    public const WindowEdge FadedEdge = WindowEdge.Top;

    /// <summary>The most lines one move up eases over; a larger jump, such as a burst of text, is a clean step.</summary>
    public const int LongestSlide = 2;

    /// <summary>
    /// The narrowest advance a character of the interface's type can have, in ems: a period or a thin letter is wider than this, so a
    /// line of a given width never holds more characters than its width over this advance.
    /// </summary>
    public const double NarrowestAdvance = 0.2;

    /// <summary>The move of the lines up by one when the bottom line wraps: the app's short decelerating ease.</summary>
    public static readonly TimeSpan Slide = TimeSpan.FromMilliseconds(140);

    /// <summary>The lines the window shows of a text laid out in <paramref name="lines"/> lines.</summary>
    public static int Height(int lines) => Math.Clamp(lines, 0, Shown);

    /// <summary>Whether a text of <paramref name="lines"/> lines shows its oldest shown line under the fade.</summary>
    public static bool IsFaded(int lines) => lines > Whole;

    /// <summary>The laid-out lines above the window, out of sight.</summary>
    public static int Above(int lines) => Math.Max(0, lines - Shown);

    /// <summary>The whole lines of a laid-out height <paramref name="height"/> at a line pitch of <paramref name="pitch"/>.</summary>
    public static int Lines(double height, double pitch) => pitch > 0 && height > 0 ? (int)Math.Round(height / pitch, MidpointRounding.AwayFromZero) : 0;

    /// <summary>
    /// The characters a tail must hold to be certain to fill the window and the line kept above it at a width of <paramref name="width"/>
    /// in type of <paramref name="fontSize"/>, with a line to spare for the word the tail starts after.
    /// </summary>
    public static int Budget(double width, double fontSize)
    {
        double advance = (fontSize > 0 ? fontSize : 13) * NarrowestAdvance;
        double wide = double.IsFinite(width) && width > 0 ? width : 4_000;
        int perLine = (int)Math.Ceiling(wide / advance);
        return (Kept + 1) * Math.Max(1, perLine);
    }

    /// <summary>
    /// Where in <paramref name="raw"/> a tail of at least <paramref name="budget"/> shown characters starts: at the start of a word, or
    /// at 0 when the whole text is shorter. A run of white space counts as the one character it is shown as.
    /// </summary>
    public static int TailStart(ReadOnlySpan<char> raw, int budget)
    {
        int at = raw.Length;
        while (at > 0 && char.IsWhiteSpace(raw[at - 1]))
        {
            at--;
        }

        int count = 0;
        while (at > 0 && count < budget)
        {
            if (char.IsWhiteSpace(raw[at - 1]))
            {
                while (at > 0 && char.IsWhiteSpace(raw[at - 1]))
                {
                    at--;
                }
            }
            else
            {
                at--;
            }

            count++;
        }

        if (at == 0)
        {
            return 0;
        }

        // Forward to the start of the next word, so the tail never begins inside one; a text without a break keeps the cut as it is.
        int word = at;
        while (word < raw.Length && !char.IsWhiteSpace(raw[word]))
        {
            word++;
        }

        while (word < raw.Length && char.IsWhiteSpace(raw[word]))
        {
            word++;
        }

        return word < raw.Length ? word : at;
    }

    /// <summary>
    /// The text the window shows of <paramref name="raw"/>: white space at its start and its end left out (a paragraph's break shows once
    /// its next word comes), a run of white space with a line break in it one line break, and any other run one space. Blank lines would
    /// spend the window's few lines on nothing.
    /// </summary>
    public static string Text(ReadOnlySpan<char> raw)
    {
        var shown = new StringBuilder(raw.Length);
        Walk(raw, shown, until: -1);
        return shown.ToString();
    }

    /// <summary>
    /// The index in <paramref name="raw"/> of the character shown at <paramref name="shownIndex"/> of <see cref="Text"/>; for a shown
    /// break, the next word's. The text shown from there is the text shown from <paramref name="shownIndex"/> on.
    /// </summary>
    public static int RawIndex(ReadOnlySpan<char> raw, int shownIndex) => Walk(raw, shown: null, until: Math.Max(0, shownIndex));

    /// <summary>
    /// How many lines a change of the first shown line from <paramref name="before"/> to <paramref name="after"/> (each counted from the
    /// same start) moves the text up by an ease: one or two; zero for no move, a move back, or a jump.
    /// </summary>
    public static int SlideLines(int before, int after) => before >= 0 && after - before is var moved && moved is > 0 and <= LongestSlide ? moved : 0;

    /// <summary>
    /// Across the faded line, from 0 at its top to 1 at its foot: where it is clear and where it has the text's full colour. Clear at the
    /// window's edge.
    /// </summary>
    public static (double Clear, double Full) Across(WindowEdge edge = FadedEdge) => edge == WindowEdge.Top ? (0, 1) : (1, 0);

    /// <summary>
    /// The band of the window, from its top, where the faded line stands, for <paramref name="lines"/> laid-out lines at
    /// <paramref name="pitch"/>: one line at the faded edge; null when no line fades. The band stays on the window while lines move under it.
    /// </summary>
    public static (double Top, double Bottom)? Band(int lines, double pitch, WindowEdge edge = FadedEdge) =>
        !IsFaded(lines) ? null
        : edge == WindowEdge.Top ? (0, pitch)
        : ((Shown - 1) * pitch, Shown * pitch);

    /// <summary>
    /// The app's decelerating curve (cubic Bézier 0.1, 0.9, 0.2, 1, as <c>Motion</c> eases a block opening) at the share
    /// <paramref name="progress"/> of the time.
    /// </summary>
    public static double Ease(double progress)
    {
        if (progress <= 0)
        {
            return 0;
        }

        if (progress >= 1)
        {
            return 1;
        }

        // Solve x(s) = progress by halving: x is monotone in s for these control points.
        (double low, double high) = (0d, 1d);
        for (int step = 0; step < 40; step++)
        {
            double middle = (low + high) / 2;
            if (Bezier(middle, 0.1, 0.2) < progress)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return Bezier((low + high) / 2, 0.9, 1.0);
    }

    private static double Bezier(double s, double first, double second)
    {
        double rest = 1 - s;
        return (3 * rest * rest * s * first) + (3 * rest * s * s * second) + (s * s * s);
    }

    /// <summary>
    /// Walks <paramref name="raw"/> as <see cref="Text"/> shows it: writes what is shown into <paramref name="shown"/> when it is given,
    /// and returns the raw index at which the shown index <paramref name="until"/> is reached (the raw length when it never is).
    /// </summary>
    private static int Walk(ReadOnlySpan<char> raw, StringBuilder? shown, int until)
    {
        int at = 0;
        int written = 0;
        while (at < raw.Length && char.IsWhiteSpace(raw[at]))
        {
            at++;
        }

        while (at < raw.Length)
        {
            if (written == until)
            {
                // At a shown break, the next word's index: the text shown from either is the same.
                while (at < raw.Length && char.IsWhiteSpace(raw[at]))
                {
                    at++;
                }

                return at;
            }

            char letter = raw[at];
            if (!char.IsWhiteSpace(letter))
            {
                shown?.Append(letter);
                written++;
                at++;
                continue;
            }

            int next = at;
            bool broken = false;
            while (next < raw.Length && char.IsWhiteSpace(raw[next]))
            {
                broken |= raw[next] is '\n' or '\r';
                next++;
            }

            if (next == raw.Length)
            {
                break;
            }

            shown?.Append(broken ? '\n' : ' ');
            written++;
            at = next;
        }

        return raw.Length;
    }
}
