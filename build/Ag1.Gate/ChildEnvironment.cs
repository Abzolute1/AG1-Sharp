namespace Ag1.Gate;

/// <summary>
/// Builds the environment every gate step runs in (design spec §9.0 rule 4): offline, quiet, and with every
/// variable that looks like a credential removed, so a gate can neither reach the network by accident nor leak
/// a key into a log.
/// </summary>
internal static class ChildEnvironment
{
    /// <summary>A proxy address nothing listens on (the discard port), used to make network access fail.</summary>
    public const string DeadProxy = "http://127.0.0.1:9";

    /// <summary>The empty package feed, relative to the repository root: the only package source a gate step may use.</summary>
    public const string OfflineFeed = "build/offline-feed";

    /// <summary>NuGet's HTTP cache for gate steps, relative to the repository root. No step can fill it.</summary>
    public const string HttpCache = "artifacts/offline-http-cache";

    private static readonly string[] SecretMarkers = ["KEY", "TOKEN", "SECRET", "PASSWORD", "CREDENTIAL", "CONNECTIONSTRING"];

    /// <summary>Returns the environment for a child process derived from <paramref name="parent"/>.</summary>
    /// <param name="parent">The gate's own environment.</param>
    /// <param name="repositoryRoot">The repository root; its empty offline feed becomes the only restore source.</param>
    public static Dictionary<string, string> Build(IReadOnlyDictionary<string, string> parent, string repositoryRoot)
    {
        var child = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, string> variable in parent)
        {
            // Git configuration travels as a count and indexed key/value pairs. Filtering only KEY
            // leaves both the values and an invalid count in every Git process started by a test.
            if (!LooksLikeSecret(variable.Key) && !variable.Key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)
                && !variable.Key.StartsWith("GH_", StringComparison.OrdinalIgnoreCase))
            {
                child[variable.Key] = variable.Value;
            }
        }

        child["GIT_TERMINAL_PROMPT"] = "0";
        child["GCM_INTERACTIVE"] = "Never";
        child["AG1S_OFFLINE"] = "1";
        child["AG1S_GATE_RUN"] = "1";
        child["DOTNET_NOLOGO"] = "1";
        child["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        // Any restore a step triggers implicitly uses the same empty feed and the same locked mode as step G1.
        child["RestoreSources"] = Path.GetFullPath(Path.Combine(repositoryRoot, OfflineFeed));
        child["RestoreLockedMode"] = "true";

        // NuGet answers repeated requests from an on-disk HTTP cache for half an hour. A step that needs the network
        // would therefore pass whenever a developer restored recently, and fail only on a cold machine. Gate steps
        // get a cache of their own, which the dead proxies below keep empty, so such a step fails on every run.
        child["NUGET_HTTP_CACHE_PATH"] = Path.GetFullPath(Path.Combine(repositoryRoot, HttpCache));

        // "Offline" is enforced, not assumed: any HTTP(S) request a step makes is sent to a closed local port and
        // fails at once. Loopback stays reachable for the fixture servers of later phases.
        child["HTTP_PROXY"] = DeadProxy;
        child["HTTPS_PROXY"] = DeadProxy;
        child["ALL_PROXY"] = DeadProxy;
        child["NO_PROXY"] = "localhost,127.0.0.1,::1";

        string installer = Path.Combine(
            parent.GetValueOrDefault("ProgramFiles(x86)") ?? @"C:\Program Files (x86)",
            "Microsoft Visual Studio",
            "Installer");
        child["PATH"] = installer + Path.PathSeparator + (child.GetValueOrDefault("PATH") ?? string.Empty);
        return child;
    }

    /// <summary>Whether a variable name contains a secret marker in any casing.</summary>
    public static bool LooksLikeSecret(string name) =>
        SecretMarkers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase));

    /// <summary>The gate's own environment as a dictionary.</summary>
    public static Dictionary<string, string> Current()
    {
        var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                current[key] = value;
            }
        }

        return current;
    }
}
