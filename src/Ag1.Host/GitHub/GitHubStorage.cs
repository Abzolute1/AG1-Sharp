using System.Buffers;
using System.Text.RegularExpressions;
using Ag1.Domain.GitHub;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.GitHub;

/// <summary>
/// GitHub's storage for the logs of Actions jobs (GitHub stage 2). The API answers a job's log with a redirect to a short-lived signed
/// address on one of two kinds of host, and nothing else is followed: <c>productionresultssa</c><i>N</i><c>.blob.core.windows.net</c> and
/// any host under <c>actions.githubusercontent.com</c>, over HTTPS on port 443, through the Host's one egress, without the token, once.
/// The end of the log is kept, where a failure is.
/// </summary>
internal static partial class GitHubStorage
{
    /// <summary>The hosts followed, as the user guide names them.</summary>
    public const string Hosts = "productionresultssa*.blob.core.windows.net and *.actions.githubusercontent.com";

    /// <summary>The most bytes of a log read.</summary>
    public const long MaxLogBytes = 64L * 1024 * 1024;

    /// <summary>Whether <paramref name="pathAndQuery"/> asks for a job's log.</summary>
    public static bool IsLogs(string pathAndQuery) =>
        GitHubEndpoints.Find("GET", pathAndQuery) is { Template: "/repos/{owner}/{repo}/actions/jobs/{id}/logs" };

    /// <summary>Whether <paramref name="address"/> is one of GitHub's log storage hosts.</summary>
    public static bool Allowed(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) && address.Port == 443 && address.UserInfo.Length == 0
            && (BlobHost().IsMatch(address.IdnHost) || address.IdnHost.EndsWith(".actions.githubusercontent.com", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Reads the log at <paramref name="location"/>; a host that is not GitHub's storage is refused before anything is sent.</summary>
    public static async Task<GitHubAnswer> FollowAsync(IEgressClient egress, string? location, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(egress);
        if (!Uri.TryCreate(location, UriKind.Absolute, out Uri? address) || !Allowed(address))
        {
            return new GitHubAnswer(502, [], [], Truncated: false)
            {
                Problem = $"GitHub sent the log to {(address?.IdnHost is { Length: > 0 } host ? host : "an address")} that is not its log storage ({Hosts}), so it was not read.",
            };
        }

        string origin = address.GetLeftPart(UriPartial.Authority);
        var request = new EgressRequest("GET", address, [], [], null, new EgressScope([origin], Local: false));
        EgressResponse response = await egress.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await using (response.ConfigureAwait(false))
        {
            (byte[] tail, bool cut) = await TailAsync(response.Body, cancellationToken).ConfigureAwait(false);
            return new GitHubAnswer(response.Status, response.Headers, tail, cut)
            {
                Problem = response.Status is >= 200 and < 300 ? null : $"GitHub's log storage answered {response.Status}; the log may have expired. Read the run again with run_view.",
            };
        }
    }

    /// <summary>The last <see cref="GitHubResponse.MaxBytes"/> of the body, read to at most <see cref="MaxLogBytes"/>, and whether any was dropped.</summary>
    private static async Task<(byte[] Tail, bool Cut)> TailAsync(Stream body, CancellationToken cancellationToken)
    {
        var kept = new ArrayBufferWriter<byte>();
        byte[] chunk = new byte[64 * 1024];
        long total = 0;
        bool cut = false;
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0 && total < MaxLogBytes)
        {
            total += read;
            kept.Write(chunk.AsSpan(0, read));
            if (kept.WrittenCount > 2 * GitHubResponse.MaxBytes)
            {
                byte[] last = kept.WrittenSpan[^GitHubResponse.MaxBytes..].ToArray();
                kept.Clear();
                kept.Write(last);
                cut = true;
            }
        }

        cut |= kept.WrittenCount > GitHubResponse.MaxBytes || total >= MaxLogBytes;
        return (kept.WrittenCount > GitHubResponse.MaxBytes ? kept.WrittenSpan[^GitHubResponse.MaxBytes..].ToArray() : kept.WrittenSpan.ToArray(), cut);
    }

    [GeneratedRegex("^productionresultssa[0-9]{1,3}\\.blob\\.core\\.windows\\.net$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex BlobHost();
}
