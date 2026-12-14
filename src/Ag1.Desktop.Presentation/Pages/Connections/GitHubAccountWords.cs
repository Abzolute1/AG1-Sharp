using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The words of Settings → GitHub's account (the owner's brief of 2026-12-03): which way the one "Connect GitHub" button takes, the one
/// sentence when nothing is connected, the connected row's lines, and the filter that keeps the Host's setup words ("not set up", "client
/// id", "device flow") from ever reaching a person. Every sentence a person reads about the account comes from here.
/// </summary>
public static class GitHubAccountWords
{
    /// <summary>The one primary button's words.</summary>
    public const string Connect = "Connect GitHub";

    /// <summary>Where the GitHub CLI is downloaded.</summary>
    public static Uri CliPage { get; } = new("https://cli.github.com");

    /// <summary>The words a person must never read: they name how AG1 Sharp is built, not what to do.</summary>
    public static IReadOnlyList<string> Hidden { get; } = ["not set up", "client id", "client_id", "device flow"];

    /// <summary>The way "Connect GitHub" takes: AG1 Sharp's app when it is offered, else the GitHub CLI when installed; null for neither.</summary>
    public static string? PrimaryWay(GitHubStatusBody? status) =>
        Available(status, GitHubWays.Device) ? GitHubWays.Device : Available(status, GitHubWays.Cli) ? GitHubWays.Cli : null;

    /// <summary>Whether "Other ways to connect" offers the GitHub CLI: it is installed and AG1 Sharp's app is the primary way.</summary>
    public static bool CliInFold(GitHubStatusBody? status) => string.Equals(PrimaryWay(status), GitHubWays.Device, StringComparison.Ordinal) && Available(status, GitHubWays.Cli);

    /// <summary>Whether <paramref name="way"/> can be used on this PC now.</summary>
    public static bool Available(GitHubStatusBody? status, string way) => status?.Ways.Any(offered => offered.Available && string.Equals(offered.Id, way, StringComparison.Ordinal)) == true;

    /// <summary>The one sentence when GitHub is not connected.</summary>
    public static string NotConnected(GitHubStatusBody? status) => PrimaryWay(status) switch
    {
        GitHubWays.Device => "Connect your GitHub account, then choose what models may do in each repository. You approve it on GitHub; AG1 Sharp never sees your password.",
        GitHubWays.Cli => "Connect your GitHub account through the GitHub CLI on this PC, then choose what models may do in each repository. You approve it on GitHub in your browser.",
        _ => "To connect GitHub, install the GitHub CLI, or paste a token you made on GitHub.",
    };

    /// <summary>"Connected with the GitHub CLI".</summary>
    public static string ConnectedWith(GitHubStatusBody status)
    {
        ArgumentNullException.ThrowIfNull(status);
        string how = Clean(status.WayWords, string.Empty) is { Length: > 0 } words ? words : status.Way switch
        {
            GitHubWays.Device => "AG1 Sharp's GitHub app",
            GitHubWays.Cli => "the GitHub CLI",
            _ => "a token",
        };
        return "Connected with " + how;
    }

    /// <summary>"Renews by itself until 3 June 2027", "Expires 3 June 2027", "Renews by itself", or empty when GitHub states neither.</summary>
    public static string Term(GitHubStatusBody status, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(status);
        string? day = Day(status.ExpiresAt, zone);
        return (status.Renews, day) switch
        {
            (true, { } until) => "Renews by itself until " + until,
            (true, null) => "Renews by itself",
            (false, { } until) => "Expires " + until,
            _ => string.Empty,
        };
    }

    /// <summary>The account's initials, from its name or else its login: "ML" for Mona Lisa, "O" for octocat.</summary>
    public static string Initials(GitHubStatusBody status)
    {
        ArgumentNullException.ThrowIfNull(status);
        string[] words = (status.Name is { Length: > 0 } name ? name : status.Login ?? "?").Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length switch
        {
            0 => "?",
            1 => char.ToUpperInvariant(words[0][0]).ToString(),
            _ => string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[^1][0])),
        };
    }

    /// <summary>The name the row shows in the medium weight: the account's name, else its login.</summary>
    public static string AccountName(GitHubStatusBody status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.Name is { Length: > 0 } name ? name : status.Login ?? "GitHub";
    }

    /// <summary>The login under a name, "@octocat"; empty when the name is the login.</summary>
    public static string AccountLogin(GitHubStatusBody status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.Name is { Length: > 0 } && status.Login is { Length: > 0 } login ? "@" + login : string.Empty;
    }

    /// <summary>Why a window that is not the owner's changes nothing here.</summary>
    public const string NotOwner = "Only the window AG1 Sharp opened for you can connect GitHub or change what models may do there. This window shows the connection.";

    /// <summary>The words of a refusal that named how AG1 Sharp is built.</summary>
    public const string Refused = "GitHub could not be connected this way. Try another way to connect.";

    /// <summary>The sentence when AG1 Sharp's app is authorised but installed on no account.</summary>
    public const string NotInstalledLine = "AG1 Sharp's GitHub app is not installed on any of your accounts yet, so it can see no repositories.";

    /// <summary>Whether AG1 Sharp's app is authorised but installed on no account: connected by the app, with an empty list of installations.</summary>
    public static bool NotInstalled(GitHubStatusBody? status) =>
        status is { Connected: true, Installations.Count: 0 } && string.Equals(status.Way, GitHubWays.Device, StringComparison.Ordinal);

    /// <summary>The Host's link to install AG1 Sharp's app on an account (a GitHub page ending in <c>/installations/new</c>); null when it gives none.</summary>
    public static GitHubLinkBody? InstallLink(GitHubStatusBody? status) =>
        status?.Links?.FirstOrDefault(static link => GitHubPage(link.Page) is { } page && page.AbsolutePath.TrimEnd('/').EndsWith("/installations/new", StringComparison.OrdinalIgnoreCase));

    /// <summary>What happened to a connection that no longer waits.</summary>
    public static string Ended(GitHubConnectBody flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return flow.State switch
        {
            "connected" => Clean(flow.Message, "GitHub is connected."),
            "cancelled" => "Stopped. GitHub was not connected.",
            "expired" => "The code expired before it was approved. Choose " + Connect + " to get a new one.",
            _ => Clean(flow.Message, Refused),
        };
    }

    /// <summary>What to do while GitHub waits for the owner.</summary>
    public static string Waiting(GitHubConnectBody flow, bool copied)
    {
        ArgumentNullException.ThrowIfNull(flow);
        if (flow.Code is null)
        {
            return "Finish on GitHub in your browser. This page goes on by itself once you approve.";
        }

        return copied
            ? "GitHub opened in your browser. Paste the code there and approve. This page goes on by itself once you do."
            : "GitHub opened in your browser. Enter this code there and approve. This page goes on by itself once you do.";
    }

    /// <summary>
    /// <paramref name="words"/> as a person may read them: null, empty or naming how AG1 Sharp is built gives <paramref name="fallback"/>.
    /// </summary>
    public static string Clean(string? words, string fallback) =>
        words is { Length: > 0 } && !Hidden.Any(hidden => words.Contains(hidden, StringComparison.OrdinalIgnoreCase)) ? words : fallback;

    /// <summary>A page on GitHub a button may open: https, on github.com or one of its own hosts; null for anything else.</summary>
    public static Uri? GitHubPage(string? page) =>
        Uri.TryCreate(page, UriKind.Absolute, out Uri? address)
        && string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
        && (string.Equals(address.Host, "github.com", StringComparison.OrdinalIgnoreCase) || address.Host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase))
            ? address
            : null;

    /// <summary>A day in words, "3 June 2027", in <paramref name="zone"/>; null when <paramref name="at"/> is not a time.</summary>
    public static string? Day(string? at, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset when)
            ? TimeZoneInfo.ConvertTime(when, zone).ToString("d MMMM yyyy", CultureInfo.InvariantCulture)
            : null;
    }
}
