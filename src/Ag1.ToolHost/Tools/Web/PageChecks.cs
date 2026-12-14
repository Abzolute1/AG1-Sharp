namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// Pages that are not the page asked for (2026-12-03): a check that a visitor is human (Cloudflare's "Just a moment...", a CAPTCHA)
/// and a page that shows nothing without JavaScript. Such a page is never answered and never read as the page: the fetch fails with
/// words that say so, <c>{site}</c> standing for the site's name.
/// </summary>
internal static class PageChecks
{
    /// <summary>The most characters of text a check page has; a page with more is read as a page.</summary>
    public const int MaxCheckText = 600;

    private static readonly string[] CheckTitles = ["just a moment", "attention required", "verifying you are human", "are you a robot", "access denied", "ddos-guard", "security check", "human verification", "please verify you are a human"];
    private static readonly string[] CheckMarks = ["challenge-platform", "cf-chl", "cf_chl", "g-recaptcha", "h-captcha", "hcaptcha.com", "captcha-delivery", "px-captcha", "/anomaly.js"];
    private static readonly string[] ScriptMarks = ["enable javascript", "javascript is required", "javascript is disabled", "turn on javascript", "needs javascript", "requires javascript"];

    /// <summary>Why the page is not the page asked for, or null when it is.</summary>
    public static string? Challenge(string title, string text, string html)
    {
        if (text.Length > MaxCheckText)
        {
            return null;
        }

        string lowerTitle = title.ToLowerInvariant();
        string lowerHtml = html.Length > 200_000 ? html[..200_000].ToLowerInvariant() : html.ToLowerInvariant();
        if (CheckTitles.Any(lowerTitle.Contains) || CheckMarks.Any(lowerHtml.Contains))
        {
            return "{site} answered with a check that a visitor is human instead of the page, which web_fetch does not pass. Try another source.";
        }

        string lowerText = text.ToLowerInvariant();
        int shown = text.Trim().Length;
        return (shown < 200 && (ScriptMarks.Any(lowerText.Contains) || ScriptMarks.Any(lowerHtml.Contains))) || (shown < 50 && CountOf(lowerHtml, "<script") >= 3)
            ? "{site} shows this page only with JavaScript, which web_fetch does not run, so it has no text to read. Try another source or a text version of the page."
            : null;
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;
        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0 && count < 100; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
