using System.Globalization;

namespace Ag1.Desktop.Presentation.Design;

/// <summary>
/// How the window looks and reads, as the owner sets it in Settings → Appearance (2026-12-03: "I need to be able to customize the UI
/// myself, font size and overall sizes"): the interface size, the conversation's and code's text sizes, the density, the two fonts and
/// ligatures in code, the conversation's width, and less motion. Every value is held in its range: a size off its steps or out of its
/// bounds is brought to the nearest one allowed, a font name that could not be a family's is the default's. Kept in
/// <see cref="DisplayPreferences"/>, one <c>name=value</c> line each.
/// </summary>
/// <param name="InterfaceScale">The interface size in percent, 80 to 150 in steps of 5: text, rows, controls and spacing together.</param>
/// <param name="TextSize">The conversation's text in pixels, 12 to 20.</param>
/// <param name="CodeSize">Code's text in pixels (blocks, commands, diffs), 11 to 18.</param>
/// <param name="Density">How much space rows and lists take.</param>
/// <param name="InterfaceFont">The interface's font family: <see cref="DefaultInterfaceFont"/> (bundled) or one installed on the PC.</param>
/// <param name="CodeFont">Code's font family: <see cref="DefaultCodeFont"/> (bundled) or one installed on the PC.</param>
/// <param name="Ligatures">Whether code joins characters such as <c>-></c> into one symbol.</param>
/// <param name="Width">How wide the conversation may grow.</param>
/// <param name="ReduceMotion">Whether animations are off, whatever Windows says.</param>
public sealed record Appearance(
    int InterfaceScale,
    int TextSize,
    int CodeSize,
    Density Density,
    string InterfaceFont,
    string CodeFont,
    bool Ligatures,
    ConversationWidth Width,
    bool ReduceMotion)
{
    /// <summary>The smallest interface size, in percent.</summary>
    public const int MinScale = 80;

    /// <summary>The largest interface size, in percent.</summary>
    public const int MaxScale = 150;

    /// <summary>The interface size's step, in percent: whole steps keep layout rounding even.</summary>
    public const int ScaleStep = 5;

    /// <summary>The conversation's smallest and largest text, in pixels.</summary>
    public const int MinText = 12;

    /// <summary>The conversation's largest text, in pixels.</summary>
    public const int MaxText = 20;

    /// <summary>Code's smallest text, in pixels.</summary>
    public const int MinCode = 11;

    /// <summary>Code's largest text, in pixels.</summary>
    public const int MaxCode = 18;

    /// <summary>The bundled interface font.</summary>
    public const string DefaultInterfaceFont = "Geist";

    /// <summary>The bundled code font.</summary>
    public const string DefaultCodeFont = "Geist Mono";

    private const string ScaleKey = "ui.scale";
    private const string TextKey = "text.size";
    private const string CodeKey = "code.size";
    private const string DensityKey = "density";
    private const string InterfaceFontKey = "font.ui";
    private const string CodeFontKey = "font.code";
    private const string LigaturesKey = "code.ligatures";
    private const string WidthKey = "conversation.width";
    private const string MotionKey = "motion.reduced";

    /// <summary>The design's own: 100 %, 15 px reading text, 13 px code, comfortable, Geist and Geist Mono, no ligatures, 760 px.</summary>
    public static Appearance Default { get; } = new(100, 15, 13, Density.Comfortable, DefaultInterfaceFont, DefaultCodeFont, Ligatures: false, ConversationWidth.Standard, ReduceMotion: false);

    /// <summary>The interface sizes offered, in percent.</summary>
    public static IReadOnlyList<int> Scales { get; } = [.. Enumerable.Range(0, ((MaxScale - MinScale) / ScaleStep) + 1).Select(static step => MinScale + (step * ScaleStep))];

    /// <summary>The factor the root of the window is scaled by: 1 at 100 %.</summary>
    public double ScaleFactor => InterfaceScale / 100.0;

    /// <summary>The widest the conversation's column may be, in pixels; infinity for <see cref="ConversationWidth.Full"/>.</summary>
    public double ColumnWidth => WidthOf(Width);

    /// <summary>This appearance with every value in its range.</summary>
    public Appearance Clamped() => this with
    {
        InterfaceScale = ClampScale(InterfaceScale),
        TextSize = Math.Clamp(TextSize, MinText, MaxText),
        CodeSize = Math.Clamp(CodeSize, MinCode, MaxCode),
        Density = Enum.IsDefined(Density) ? Density : Density.Comfortable,
        InterfaceFont = FontOr(InterfaceFont, DefaultInterfaceFont),
        CodeFont = FontOr(CodeFont, DefaultCodeFont),
        Width = Enum.IsDefined(Width) ? Width : ConversationWidth.Standard,
    };

    /// <summary>The nearest interface size offered to <paramref name="percent"/>.</summary>
    public static int ClampScale(int percent)
    {
        int clamped = Math.Clamp(percent, MinScale, MaxScale);
        return (int)(Math.Round((clamped - MinScale) / (double)ScaleStep, MidpointRounding.AwayFromZero) * ScaleStep) + MinScale;
    }

    /// <summary>The widest a conversation of <paramref name="width"/> may be, in pixels; infinity for the full window.</summary>
    public static double WidthOf(ConversationWidth width) => width switch
    {
        ConversationWidth.Narrow => 640,
        ConversationWidth.Wide => 920,
        ConversationWidth.Full => double.PositiveInfinity,
        _ => 760,
    };

    /// <summary>What the width's choice says: "Standard, 760 px", "Full width".</summary>
    public static string WordsOf(ConversationWidth width) => width == ConversationWidth.Full
        ? "Full width"
        : string.Create(CultureInfo.InvariantCulture, $"{width}, {WidthOf(width)} px");

    /// <summary>This appearance as the preferences file's lines.</summary>
    public IEnumerable<string> Lines()
    {
        Appearance kept = Clamped();
        yield return string.Create(CultureInfo.InvariantCulture, $"{ScaleKey}={kept.InterfaceScale}");
        yield return string.Create(CultureInfo.InvariantCulture, $"{TextKey}={kept.TextSize}");
        yield return string.Create(CultureInfo.InvariantCulture, $"{CodeKey}={kept.CodeSize}");
        yield return DensityKey + "=" + kept.Density;
        yield return InterfaceFontKey + "=" + kept.InterfaceFont;
        yield return CodeFontKey + "=" + kept.CodeFont;
        yield return LigaturesKey + "=" + kept.Ligatures;
        yield return WidthKey + "=" + kept.Width;
        yield return MotionKey + "=" + kept.ReduceMotion;
    }

    /// <summary>
    /// Whether <paramref name="key"/> is one of the appearance's; then <paramref name="read"/> is this appearance with the line read into it
    /// (a value that cannot be read leaves it as it was, one out of range is brought into range).
    /// </summary>
    public bool TryRead(string key, string value, out Appearance read)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        read = this;
        switch (key)
        {
            case ScaleKey when Int(value) is { } scale:
                read = this with { InterfaceScale = ClampScale(scale) };
                break;
            case TextKey when Int(value) is { } text:
                read = this with { TextSize = Math.Clamp(text, MinText, MaxText) };
                break;
            case CodeKey when Int(value) is { } code:
                read = this with { CodeSize = Math.Clamp(code, MinCode, MaxCode) };
                break;
            case DensityKey when Enum.TryParse(value, ignoreCase: false, out Density density) && Enum.IsDefined(density):
                read = this with { Density = density };
                break;
            case InterfaceFontKey:
                read = this with { InterfaceFont = FontOr(value, DefaultInterfaceFont) };
                break;
            case CodeFontKey:
                read = this with { CodeFont = FontOr(value, DefaultCodeFont) };
                break;
            case LigaturesKey when bool.TryParse(value, out bool ligatures):
                read = this with { Ligatures = ligatures };
                break;
            case WidthKey when Enum.TryParse(value, ignoreCase: false, out ConversationWidth width) && Enum.IsDefined(width):
                read = this with { Width = width };
                break;
            case MotionKey when bool.TryParse(value, out bool reduced):
                read = this with { ReduceMotion = reduced };
                break;
            case ScaleKey or TextKey or CodeKey or DensityKey or LigaturesKey or WidthKey or MotionKey:
                break;
            default:
                return false;
        }

        return true;
    }

    /// <summary><paramref name="name"/> trimmed when it could name a font family, else <paramref name="fallback"/>.</summary>
    public static string FontOr(string? name, string fallback)
    {
        string trimmed = name?.Trim() ?? string.Empty;
        return trimmed.Length is > 0 and <= 64 && trimmed.IndexOfAny([',', '#', '\n', '\r', '|', '<', '>', '"']) < 0 ? trimmed : fallback;
    }

    private static int? Int(string value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int read) ? read : null;
}
