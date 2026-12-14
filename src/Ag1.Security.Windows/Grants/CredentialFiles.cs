namespace Ag1.Security.Windows.Grants;

/// <summary>
/// The files that hold credentials wherever they lie (audit 2026-12-02, C9): a toolchain is readable by every container of
/// every workspace, so a tree that holds one is not granted. Some names always hold a secret (a private key, a stored git
/// credential); a package manager's configuration only when it carries a token or a password, which its text shows.
/// </summary>
internal static class CredentialFiles
{
    private const int MostBytesRead = 256 * 1024;

    private static readonly string[] AlwaysSecret =
    [
        ".git-credentials", ".netrc", "_netrc", ".pypirc", ".pgpass", "pgpass.conf", "credentials.toml", "id_rsa", "id_dsa", "id_ecdsa", "id_ed25519",
        "id_ecdsa_sk", "id_ed25519_sk", "settings-security.xml",
    ];

    // A configuration file, and the text that shows it carries a secret. Maven's settings.xml and Gradle's properties are not
    // read here: the copies a JDK or a build tool ships hold the words in their comments; the user's own are in
    // GrantEnvironment.ProfileCredentialFiles, refused whether or not they carry one.
    private static readonly (string Name, string[] Markers)[] SecretWhenMarked =
    [
        (".npmrc", ["_authToken", "_auth", "_password"]),
        (".yarnrc.yml", ["npmAuthToken", "npmAuthIdent"]),
        ("NuGet.Config", ["packageSourceCredentials", "ClearTextPassword"]),
    ];

    /// <summary>Whether a file of this name may hold credentials, and so is opened to find out.</summary>
    public static bool IsCandidate(ReadOnlySpan<char> name)
    {
        foreach (string secret in AlwaysSecret)
        {
            if (name.Equals(secret, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach ((string marked, _) in SecretWhenMarked)
        {
            if (name.Equals(marked, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the file at <paramref name="path"/> holds credentials: by its name alone, or by a marker in its first 256 KiB. A
    /// file that cannot be read is taken to hold them, so that a grant is refused rather than made on a guess.
    /// </summary>
    public static bool Holds(string path)
    {
        string name = Path.GetFileName(path);
        if (AlwaysSecret.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        string[]? markers = SecretWhenMarked.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)).Markers;
        if (markers is null)
        {
            return false;
        }

        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] buffer = new byte[(int)Math.Min(file.Length, MostBytesRead)];
            file.ReadExactly(buffer);
            string text = System.Text.Encoding.UTF8.GetString(buffer);
            return markers.Any(marker => text.Contains(marker, StringComparison.Ordinal));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
