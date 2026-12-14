using System.Text;

namespace Ag1.Host.GitHub.Git;

/// <summary>
/// GitHub's answer to a push (gitprotocol-pack, "report-status"): <c>unpack ok</c> and <c>ok refs/heads/branch</c> when it took the push;
/// otherwise the reason, with what GitHub wrote on the message band (where it says <c>GH006</c>, <c>GH013</c> and the like). With
/// side-band-64k the report travels on band 1 inside packet lines of its own.
/// </summary>
internal static class GitPushReport
{
    /// <summary>The most bytes of messages kept.</summary>
    public const int MaxSaid = 16 * 1024;

    /// <summary>Reads the answer: null and GitHub's messages when it took the push of <paramref name="branch"/>; else the reason and the messages.</summary>
    /// <exception cref="InvalidDataException">The answer is not a report.</exception>
    public static async Task<(string? Reason, string Said)> ReadAsync(Stream body, string branch, CancellationToken cancellationToken)
    {
        using var report = new MemoryStream();
        var said = new StringBuilder();
        string? fatal = null;
        bool? banded = null;
        while (await GitPackets.ReadAsync(body, cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                if (banded != true)
                {
                    break;
                }

                continue;
            }

            banded ??= line[0] is 1 or 2 or 3;
            if (banded == false)
            {
                // No side band: the lines are the report itself.
                WriteLine(report, line);
                continue;
            }

            switch (line[0])
            {
                case 1:
                    report.Write(line.AsSpan(1));
                    break;
                case 2 when said.Length < MaxSaid:
                    said.Append(Encoding.UTF8.GetString(line.AsSpan(1)));
                    break;
                case 3:
                    fatal = Encoding.UTF8.GetString(line.AsSpan(1)).Trim();
                    break;
                default:
                    break;
            }
        }

        string messages = said.ToString().Replace("\r", "\n", StringComparison.Ordinal);
        if (fatal is not null)
        {
            return (fatal, messages);
        }

        report.Position = 0;
        return await OutcomeAsync(report, branch, messages, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The report's outcome for <paramref name="branch"/>.</summary>
    private static async Task<(string? Reason, string Said)> OutcomeAsync(MemoryStream report, string branch, string messages, CancellationToken cancellationToken)
    {
        string? unpack = null;
        string? outcome = null;
        while (await GitPackets.ReadAsync(report, cancellationToken).ConfigureAwait(false) is { Length: > 0 } entry)
        {
            string text = GitPackets.Text(entry);
            if (text.StartsWith("unpack ", StringComparison.Ordinal))
            {
                unpack = text[7..];
            }
            else if (text.StartsWith("ok refs/heads/" + branch, StringComparison.Ordinal) && text.Length == 14 + branch.Length)
            {
                outcome = string.Empty;
            }
            else if (text.StartsWith("ng refs/heads/" + branch + " ", StringComparison.Ordinal))
            {
                outcome = text[(15 + branch.Length)..];
            }
        }

        if (unpack is null)
        {
            throw new InvalidDataException("GitHub's answer to the push is not a report of it.");
        }

        if (!string.Equals(unpack, "ok", StringComparison.Ordinal))
        {
            return ("GitHub could not take the commits sent (" + unpack + ")", messages);
        }

        return outcome switch
        {
            null => ("GitHub did not report on the branch", messages),
            { Length: 0 } => (null, messages),
            _ => (outcome, messages),
        };
    }

    private static void WriteLine(MemoryStream into, byte[] line)
    {
        into.Write(Encoding.ASCII.GetBytes((line.Length + 4).ToString("x4", System.Globalization.CultureInfo.InvariantCulture)));
        into.Write(line);
    }
}
