using Ag1.Domain.Ids;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// What a launch in the host-control tier T4 runs with besides the user's token (2026-12-03, a command run with the user's full
/// rights): the user's own profile folders, search path and proxy, so that the toolchains find their caches, credentials and
/// network as they do in the user's own terminal; and nothing else of the Host's environment, so that no key or token the Host
/// was started with reaches the command. Its current directory is the session's own folder in the data root. Unless the owner's switch
/// says otherwise (GitHub stage 2), it finds no GitHub sign-in: git's helpers give github.com nothing, an SSH address of github.com is
/// read as its HTTPS one, the GitHub CLI's folder is an empty one and nothing prompts. A seat belt, not a wall: the command still runs
/// as the user and can read their files.
/// </summary>
internal static class UserTier
{
    /// <summary>The variables taken from the Host's environment, as the user's terminal has them; a name it lacks is left out.</summary>
    private static readonly string[] Inherited =
    [
        "SystemRoot", "windir", "ComSpec", "PATHEXT", "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "OS", "SystemDrive",
        "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432",
        "ProgramData", "ALLUSERSPROFILE", "PUBLIC", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "HOMEDRIVE", "HOMEPATH", "USERNAME",
        "USERDOMAIN", "COMPUTERNAME", "TEMP", "TMP", "DOTNET_ROOT", "JAVA_HOME", "HTTP_PROXY", "HTTPS_PROXY", "NO_PROXY",
    ];

    /// <summary>
    /// The child's variables: the inherited ones, <c>PATH</c> as the search directories followed by the user's own, <c>HOME</c>
    /// as the profile when the user set none, the tier and the session, then what the launch adds (already checked by
    /// <see cref="ChildEnvironmentBlock.Refusal"/>).
    /// </summary>
    public static SortedDictionary<string, string> Variables(SessionId sessionId, IReadOnlyList<string> searchDirectories, IReadOnlyDictionary<string, string>? added, Func<string, string?> environment, string? noGitHubSignIn = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Inherited)
        {
            if (environment(name) is { Length: > 0 } value)
            {
                variables[name] = value;
            }
        }

        variables["PATH"] = PathOf(searchDirectories, environment("PATH"));
        variables["HOME"] = environment("HOME") is { Length: > 0 } home ? home : variables.GetValueOrDefault("USERPROFILE", string.Empty);
        variables["AG1S_TIER"] = "T4";
        variables["AG1S_SESSION"] = sessionId.ToString();
        if (noGitHubSignIn is not null)
        {
            foreach (KeyValuePair<string, string> variable in WithoutGitHub(noGitHubSignIn))
            {
                variables[variable.Key] = variable.Value;
            }
        }

        foreach (KeyValuePair<string, string> variable in added ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            variables[variable.Key] = variable.Value;
        }

        return variables;
    }

    /// <summary>The child's <c>PATH</c>: the search directories, then the user's own <paramref name="own"/>, each folder once.</summary>
    public static string PathOf(IReadOnlyList<string> searchDirectories, string? own) =>
        string.Join(';', searchDirectories.Concat((own ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries)).Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The variables that keep the user's GitHub sign-in from a command (GitHub stage 2): git's configuration from the environment, read
    /// after every file, clears the credential helpers for github.com and reads its SSH addresses as HTTPS; the GitHub CLI looks in
    /// <paramref name="emptyFolder"/>; git and Git Credential Manager never prompt.
    /// </summary>
    public static IReadOnlyDictionary<string, string> WithoutGitHub(string emptyFolder) => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["GIT_CONFIG_COUNT"] = "3",
        ["GIT_CONFIG_KEY_0"] = "credential.https://github.com.helper",
        ["GIT_CONFIG_VALUE_0"] = string.Empty,
        ["GIT_CONFIG_KEY_1"] = "url.https://github.com/.insteadOf",
        ["GIT_CONFIG_VALUE_1"] = "git@github.com:",
        ["GIT_CONFIG_KEY_2"] = "url.https://github.com/.insteadOf",
        ["GIT_CONFIG_VALUE_2"] = "ssh://git@github.com/",
        ["GH_CONFIG_DIR"] = emptyFolder,
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GCM_INTERACTIVE"] = "never",
    };

    /// <summary>An empty folder of the session's, made when missing, where the GitHub CLI finds no sign-in.</summary>
    public static string EmptyFolder(string dataRoot, SessionId sessionId)
    {
        string folder = Path.Combine(dataRoot, "sessions", sessionId.ToString(), "no-github");
        System.IO.Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>The session's own folder for launches in T4, made when missing: <c>&lt;data root&gt;\sessions\&lt;sessionId&gt;\user</c>.</summary>
    public static string Directory(string dataRoot, SessionId sessionId)
    {
        string folder = Path.Combine(dataRoot, "sessions", sessionId.ToString(), "user");
        System.IO.Directory.CreateDirectory(folder);
        return folder;
    }
}
