using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One thing a model did on GitHub, as Settings → GitHub's Recent activity shows it: what, then where, by which model and how it ended,
/// when in local words, and GitHub's page for it.
/// </summary>
/// <param name="What">What it did, such as "Commented on issue #12".</param>
/// <param name="Repository">The repository, <c>owner/name</c>.</param>
/// <param name="Model">The model's name; empty when not known.</param>
/// <param name="Result">How it ended, such as "Done".</param>
/// <param name="When">When, in local words: "Today, 14:05".</param>
/// <param name="Link">GitHub's page for it; null for none.</param>
/// <param name="Write">Whether it wrote.</param>
public sealed record GitHubActivityRow(string What, string Repository, string Model, string Result, string When, Uri? Link, bool Write)
{
    /// <summary>The muted line under what it did: "acme/site · Qwen · Done".</summary>
    public string Line => BehaviourWords.Line([Repository, Model, Result]);

    /// <summary>The row's name for a screen reader.</summary>
    public string AccessibleName => What + " in " + Repository + (Model.Length > 0 ? " by " + Model : string.Empty) + ", " + When + ": " + Result;

    /// <summary>The row of <paramref name="entry"/>, its time said against <paramref name="now"/> in <paramref name="zone"/>.</summary>
    public static GitHubActivityRow Of(GitHubActivityEntryBody entry, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new GitHubActivityRow(
            entry.What,
            entry.Repository,
            entry.Model ?? string.Empty,
            entry.Result,
            WhenWords(entry.At, now, zone),
            GitHubAccountWords.GitHubPage(entry.Link),
            entry.Write);
    }

    /// <summary>A time in local words: "Today, 14:05", "Yesterday, 09:12", "3 Dec, 14:05", or "3 Dec 2025" in another year.</summary>
    public static string WhenWords(string at, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset when))
        {
            return string.Empty;
        }

        DateTimeOffset local = TimeZoneInfo.ConvertTime(when, zone);
        DateTime today = TimeZoneInfo.ConvertTime(now, zone).Date;
        string time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return (today - local.Date).Days switch
        {
            0 => "Today, " + time,
            1 => "Yesterday, " + time,
            _ when local.Year == today.Year => local.ToString("d MMM", CultureInfo.InvariantCulture) + ", " + time,
            _ => local.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
        };
    }
}
