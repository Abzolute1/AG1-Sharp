using System.Text;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The global git configuration a contained process gets (audit 2026-12-02, item "git works"): written by the Host into the
/// container's scratch directory at every launch and named by <c>GIT_CONFIG_GLOBAL</c>, with <c>GIT_CONFIG_NOSYSTEM</c> set.
/// It carries the user's name and email, read from their own configuration and sanitised, the workspace as a safe
/// directory, two harmless settings when the user has them, and settings that keep git off the network and away from any
/// credential. Nothing else is copied: no credential helper, include, hook path, alias, pager, editor or fsmonitor.
/// </summary>
internal static class ContainedGitConfig
{
    /// <summary>The file's name in the scratch directory.</summary>
    public const string FileName = "gitconfig";

    private const int MaxValueLength = 128;

    /// <summary>
    /// Writes the configuration for <paramref name="workspaceRoot"/> into <paramref name="scratchRoot"/> and returns its path.
    /// Launches of one session's container share the file and may run at once, and a git of an earlier launch may be reading it:
    /// a file that already says the same is left alone, and a new one is written beside it and renamed over it in one step, so
    /// that no launch fails on another's write and no reader sees half a file (measured 2026-12-03: 64 launches at once).
    /// </summary>
    public static string Write(string scratchRoot, string workspaceRoot, GitIdentity? identity = null)
    {
        string path = Path.Combine(scratchRoot, FileName);
        byte[] content = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(Text(UserSettings(), workspaceRoot, identity));
        if (Holds(path, content))
        {
            return path;
        }

        string staged = Path.Combine(scratchRoot, FileName + "." + Path.GetRandomFileName());
        File.WriteAllBytes(staged, content);
        try
        {
            File.Move(staged, path, overwrite: true);
        }
        catch (Exception busy) when (busy is IOException or UnauthorizedAccessException)
        {
            // Another launch renamed its copy in first, or a reader keeps the file from being replaced: what counts is that it
            // says what this launch needs.
            File.Delete(staged);
            if (!Holds(path, content))
            {
                throw;
            }
        }

        return path;
    }

    /// <summary>Whether the file at <paramref name="path"/> holds exactly <paramref name="content"/>; read sharing everything, so that a rename is never held up.</summary>
    private static bool Holds(string path, byte[] content)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
            if (file.Length != content.Length)
            {
                return false;
            }

            byte[] read = new byte[content.Length];
            file.ReadExactly(read);
            return read.AsSpan().SequenceEqual(content);
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The configuration's text for the user's <paramref name="settings"/> and <paramref name="workspaceRoot"/>: the user's name and email,
    /// each one they do not give taken from <paramref name="identity"/> (GitHub stage 2). A repository's own still comes first, as git reads it.
    /// </summary>
    internal static string Text(IReadOnlyDictionary<string, string> settings, string workspaceRoot, GitIdentity? identity = null)
    {
        var text = new StringBuilder();
        text.Append("# Written by AG1 Sharp for its containers at every launch; changes here do not last.\n");
        string? name = Value(settings, "user.name", static value => value.Length > 0) ?? Clean(identity?.Name);
        string? email = Value(settings, "user.email", static value => value.Length > 0) ?? Clean(identity?.Email);
        if (name is not null || email is not null)
        {
            text.Append("[user]\n");
            Line(text, "name", name);
            Line(text, "email", email);
        }

        text.Append("[safe]\n");
        Line(text, "directory", workspaceRoot.Replace('\\', '/'));
        text.Append("[core]\n");
        Line(text, "autocrlf", Value(settings, "core.autocrlf", static value => value is "true" or "false" or "input"));
        Line(text, "fsmonitor", "false");
        Line(text, "hooksPath", "NUL");
        Line(text, "askPass", string.Empty);
        text.Append("[init]\n");
        Line(text, "defaultBranch", Value(settings, "init.defaultbranch", static value => value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/')));
        text.Append("[credential]\n");
        Line(text, "helper", string.Empty);
        text.Append("[protocol]\n");
        Line(text, "allow", "never");
        return text.ToString();
    }

    /// <summary>
    /// <c>user.name</c>, <c>user.email</c>, <c>core.autocrlf</c> and <c>init.defaultbranch</c> from the user's
    /// <c>.gitconfig</c> and <c>.config\git\config</c>, the later file winning. Only those keys of those sections are read;
    /// an include is not followed. A file that cannot be read gives nothing.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> UserSettings()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in (string[])[Path.Combine(profile, ".config", "git", "config"), Path.Combine(profile, ".gitconfig")])
        {
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length <= 1024 * 1024)
                {
                    Read(File.ReadAllLines(file), settings);
                }
            }
            catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
            {
                // The user's configuration is a convenience: without it the commits carry no name until one is given.
            }
        }

        return settings;
    }

    /// <summary>Reads the wanted keys of <paramref name="lines"/> into <paramref name="settings"/>.</summary>
    internal static void Read(IEnumerable<string> lines, Dictionary<string, string> settings)
    {
        string section = string.Empty;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                int end = line.IndexOf(']', StringComparison.Ordinal);
                section = end > 1 ? line[1..end].Trim().ToLowerInvariant() : string.Empty;
                continue;
            }

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0 || section is not ("user" or "core" or "init"))
            {
                continue;
            }

            string key = section + "." + line[..equals].Trim().ToLowerInvariant();
            if (key is "user.name" or "user.email" or "core.autocrlf" or "init.defaultbranch")
            {
                settings[key] = Unquote(line[(equals + 1)..].Trim());
            }
        }
    }

    private static string Unquote(string value)
    {
        int comment = value.StartsWith('"') ? -1 : value.IndexOfAny(['#', ';']);
        string bare = comment >= 0 ? value[..comment].Trim() : value;
        return bare.Length >= 2 && bare.StartsWith('"') && bare.EndsWith('"') ? bare[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal).Replace(@"\\", @"\", StringComparison.Ordinal) : bare;
    }

    /// <summary>A value without control characters, cut to 128 characters; null for none.</summary>
    private static string? Clean(string? value) => value is null ? null : new string([.. value.Where(static c => !char.IsControl(c)).Take(MaxValueLength)]).Trim() is { Length: > 0 } clean ? clean : null;

    /// <summary>The setting, without control characters and cut to 128 characters, when it passes <paramref name="allowed"/>; else null.</summary>
    private static string? Value(IReadOnlyDictionary<string, string> settings, string key, Func<string, bool> allowed)
    {
        if (!settings.TryGetValue(key, out string? value))
        {
            return null;
        }

        string clean = new([.. value.Where(static c => !char.IsControl(c)).Take(MaxValueLength)]);
        clean = clean.Trim();
        return allowed(clean) ? clean : null;
    }

    /// <summary>One <c>key = "value"</c> line, the value quoted and escaped as git reads it; nothing when the value is null.</summary>
    private static void Line(StringBuilder text, string key, string? value)
    {
        if (value is null)
        {
            return;
        }

        text.Append('\t').Append(key).Append(" = \"").Append(value.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)).Append("\"\n");
    }
}
