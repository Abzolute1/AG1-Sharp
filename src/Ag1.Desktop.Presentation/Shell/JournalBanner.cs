using System.Text.RegularExpressions;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The slim banner under the top bar while the Host cannot save (audit J1, J4), from what <c>host.status</c> says. While the
/// journal recovers from a storage failure it says that saving is paused and retried; while it is read-only it says the Host's
/// own words and offers the repair command the Host named, to select and copy. Nothing when the journal writes.
/// </summary>
/// <param name="Kind"><see cref="HostJournalStates.Recovering"/> or <see cref="HostJournalStates.ReadOnly"/>.</param>
/// <param name="Headline">The one line the banner shows.</param>
/// <param name="Detail">The Host's words in full, for the tooltip and the disclosure; empty when it gave none.</param>
/// <param name="Command">The repair command the Host named, exactly; null when it named none.</param>
public sealed partial record JournalBanner(string Kind, string Headline, string Detail, string? Command)
{
    /// <summary>The banner's words while the journal recovers.</summary>
    public const string RecoveringWords = "Saving is paused. Retrying.";

    /// <summary>Whether the banner offers "How to repair".</summary>
    public bool HasRepair => Command is not null;

    /// <summary>Whether the journal is read-only, rather than recovering.</summary>
    public bool IsReadOnly => string.Equals(Kind, HostJournalStates.ReadOnly, StringComparison.Ordinal);

    /// <summary>
    /// What the disclosure says above the command: the Host's words between its first sentence and its repair, which say what is
    /// wrong; all of the detail after the first sentence when the Host named no command.
    /// </summary>
    public string Reason
    {
        get
        {
            string rest = Detail.StartsWith(Headline, StringComparison.Ordinal) ? Detail[Headline.Length..].Trim() : Detail;
            int repair = rest.IndexOf("To repair it", StringComparison.Ordinal);
            return (Command is not null && repair >= 0 ? rest[..repair] : rest).Trim();
        }
    }

    /// <summary>What the disclosure says under the command: the Host's words after it, such as what the repair keeps; empty with none.</summary>
    public string After
    {
        get
        {
            int at = Command is null ? -1 : Detail.IndexOf(Command, StringComparison.Ordinal);
            return at < 0 ? string.Empty : Detail[(at + Command!.Length)..].TrimStart('.', ' ').Trim();
        }
    }

    /// <summary>The step before the command, in the Host's words: stop AG1 Sharp first, when it says so.</summary>
    public string Before => Detail.Contains("stop AG1 Sharp", StringComparison.Ordinal) ? "Stop AG1 Sharp, then run:" : "Run:";

    /// <summary>What a screen reader says for the banner.</summary>
    public string AccessibleName => Detail.Length > 0 && !IsReadOnly ? Headline + " " + Detail : Headline;

    /// <summary>The banner <paramref name="status"/> calls for; null when the journal writes or nothing is known.</summary>
    public static JournalBanner? Of(HostStatusBody? status)
    {
        if (status?.JournalState is not { } state)
        {
            return null;
        }

        string detail = (status.JournalDetail ?? string.Empty).Trim();
        if (string.Equals(state, HostJournalStates.Recovering, StringComparison.Ordinal))
        {
            return new JournalBanner(state, RecoveringWords, detail, Command: null);
        }

        string? command = CommandOf(detail);
        string headline = detail.Length == 0
            ? "The journal is read-only: nothing new can be saved."
            : FirstSentence(detail);
        return new JournalBanner(HostJournalStates.ReadOnly, headline, detail, command);
    }

    /// <summary>The command the Host's words name after <c>run:</c>, exactly as written, without the full stop that ends it; null when none.</summary>
    public static string? CommandOf(string detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        Match found = RunCommand().Match(detail);
        return found.Success ? found.Groups["command"].Value.Trim() : null;
    }

    /// <summary>The detail's first sentence, up to and with its first full stop followed by a space; all of it when it has none.</summary>
    private static string FirstSentence(string detail)
    {
        int end = detail.IndexOf(". ", StringComparison.Ordinal);
        return end < 0 ? detail : detail[..(end + 1)];
    }

    [GeneratedRegex("""run:\s*(?<command>[^\s"]+(?:\s+(?:"[^"]*"|[^\s".]+))*)""", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex RunCommand();
}
