using System.Globalization;
using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted answers of Connections: the MCP servers of <see cref="McpSamples"/>, GitHub of <see cref="GitHubSamples"/>, and a vault that keeps what is set (only whether a
/// value is kept, and a made-up fingerprint), GitHub's token kept at first. Removing the token and adding it again change what it answers.
/// </summary>
public static class ConnectionSamples
{
    /// <summary>The fingerprint the scripted vault gives GitHub's token at first.</summary>
    public const string GitHubFingerprint = "3fa1c07e";

    /// <summary>Adds the answers of <c>mcp.*</c> and <c>secret.*</c> to <paramref name="calls"/>.</summary>
    public static void Install(SampleSettingsCalls calls, bool gitHubKept = true)
    {
        ArgumentNullException.ThrowIfNull(calls);
        McpSamples.Install(calls);
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        new GitHubSamples
        {
            ForgetToken = () =>
            {
                lock (kept)
                {
                    _ = kept.Remove("provider/github");
                }
            },
        }.Install(calls);
        if (gitHubKept)
        {
            kept["provider/github"] = GitHubFingerprint;
        }

        SecretStatusBody Status(string kind, string name)
        {
            lock (kept)
            {
                return kept.TryGetValue(kind + "/" + name, out string? fingerprint)
                    ? new SecretStatusBody(kind, name, Present: true, fingerprint)
                    : new SecretStatusBody(kind, name, Present: false);
            }
        }

        _ = calls.On<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, body => Status(body.Kind, body.Name))
            .On<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, body =>
            {
                lock (kept)
                {
                    kept[body.Kind + "/" + body.Name] = (body.ValueBase64.Length * 2654435761u).ToString("x8", CultureInfo.InvariantCulture);
                }

                return Status(body.Kind, body.Name);
            })
            .On<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, body =>
            {
                lock (kept)
                {
                    _ = kept.Remove(body.Kind + "/" + body.Name);
                }

                return Status(body.Kind, body.Name);
            });
    }
}
