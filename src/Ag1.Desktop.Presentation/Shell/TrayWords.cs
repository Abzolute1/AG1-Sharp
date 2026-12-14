using System.Globalization;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>The tray icon's tooltip (C37): the sessions' states in words, the ones that wait for the owner first.</summary>
public static class TrayWords
{
    /// <summary>The longest tooltip Windows shows, in characters.</summary>
    public const int MaxLength = 127;

    /// <summary>For example "AG1 Sharp · 1 needs you · 2 running", or "AG1 Sharp · nothing running".</summary>
    public static string Of(IEnumerable<SessionItem> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        SessionItem[] open = [.. sessions.Where(static session => !session.IsClosed)];
        int needing = open.Count(static session => session.NeedsOwner);
        int running = open.Count(static session => string.Equals(session.Run, "running", StringComparison.Ordinal));
        int stalled = open.Count(static session => string.Equals(session.Run, "stalled", StringComparison.Ordinal));
        var parts = new List<string> { "AG1 Sharp" };
        if (needing > 0)
        {
            parts.Add(string.Create(CultureInfo.CurrentCulture, $"{needing} needs you"));
        }

        if (running > 0)
        {
            parts.Add(string.Create(CultureInfo.CurrentCulture, $"{running} running"));
        }

        if (stalled > 0)
        {
            parts.Add(string.Create(CultureInfo.CurrentCulture, $"{stalled} stalled"));
        }

        if (parts.Count == 1)
        {
            parts.Add("nothing running");
        }

        string words = string.Join(" · ", parts);
        return words.Length <= MaxLength ? words : words[..MaxLength];
    }
}
