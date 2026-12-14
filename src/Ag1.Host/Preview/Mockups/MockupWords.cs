using System.Globalization;

namespace Ag1.Host.Preview.Mockups;

/// <summary>What the <c>mockup</c> tool tells the model (2026-12-10), in plain sentences around what the pane says of the board.</summary>
internal static class MockupWords
{
    /// <summary>The last line of an answer whose mockup the owner sees: the owner's answer is their next message.</summary>
    public const string Wait = "The user sees it now and answers in their next message: stop here and let them choose.";

    /// <summary>What was shown: the mockup's name, version, title and size.</summary>
    public static string Shown(MockupVersion kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        return string.Create(CultureInfo.InvariantCulture, $"Showed mockup {kept.Name} version {kept.Version}{Titled(kept)}, {Size(kept)}, on the chat's mockup board beside the conversation.");
    }

    /// <summary>The answer when no desktop app is open to show it.</summary>
    public static string NoDesktop(MockupVersion kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        return string.Create(CultureInfo.InvariantCulture, $"Kept mockup {kept.Name} version {kept.Version}{Titled(kept)}, {Size(kept)}, but the AG1 Sharp desktop app is not open, so nobody sees it yet. It is on the chat's mockup board, which the user opens with Show on its card in the conversation once the app is open; tell them it is there.");
    }

    /// <summary>The answer when the pane could not show it, with the pane's own words.</summary>
    public static string NotShown(MockupVersion kept, string why)
    {
        ArgumentNullException.ThrowIfNull(kept);
        return string.Create(CultureInfo.InvariantCulture, $"Kept mockup {kept.Name} version {kept.Version}{Titled(kept)}, but the preview could not show it: {why}");
    }

    private static string Titled(MockupVersion kept) => string.Equals(kept.Title, kept.Name, StringComparison.Ordinal) ? string.Empty : " \"" + kept.Title + "\"";

    private static string Size(MockupVersion kept) => kept.Measured
        ? string.Create(CultureInfo.InvariantCulture, $"{kept.Width} wide, as tall as its content")
        : string.Create(CultureInfo.InvariantCulture, $"{kept.Width}x{kept.Height}");
}
