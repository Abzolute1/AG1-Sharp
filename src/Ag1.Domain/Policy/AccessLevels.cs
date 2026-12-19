namespace Ag1.Domain.Policy;

/// <summary>
/// The three access levels the user dials (the owner's decision of 2026-12-03: "Standard default", Full access one click away,
/// Locked down the old strict tiers), and what each runs without asking. <see cref="PolicyEngine"/> decides; this is its table
/// in words, and <c>tests/Ag1.Domain.Tests/Policy/AccessLevelTableTests.cs</c> pins every row for every level.
/// </summary>
/// <remarks>
/// <para>The line: an action that stays in the open folder, contained, and can be undone (the journal and the file revisions undo
/// edits) is not asked about in Standard; one that leaves that box, or that cannot be undone, is.</para>
/// <code>
/// | Action                                                        | Locked down  | Standard     | Full access  |
/// |---------------------------------------------------------------|--------------|--------------|--------------|
/// | Chat with no folder; read, search, list, notes and memory     | runs         | runs         | runs         |
/// |   of the session                                              |              |              |              |
/// | Write or edit a file in the folder                            | asks         | runs         | runs         |
/// | Write or edit .ag1s/** or .git/** (what decides what runs)    | asks         | asks         | runs         |
/// | Command in the folder, contained (no network, writes only     | asks         | runs         | runs         |
/// |   the folder and its scratch); background jobs likewise       |              |              |              |
/// | Read-only command (planning, read-only sessions)              | runs         | runs         | runs         |
/// | The same command again with the user's own rights, after the  | never offered| asks (once,  | runs         |
/// |   sandbox blocked it (named pipe, folders above, no network,  | (denied)     | or for the   |              |
/// |   program outside the granted toolchains)                     |              | session)     |              |
/// | Web search                                                    | asks         | runs         | runs         |
/// | Web fetch, of any site, visited before or not                 | asks         | runs         | runs         |
/// | Anything else in the network tier (T3): MCP servers over the  | asks         | asks         | runs         |
/// |   network                                                     |              |              |              |
/// | Another network tool: a site not yet used in the session      | asks         | asks         | runs         |
/// |   (a site used already: runs in Standard)                     |              |              |              |
/// | After untrusted content was read: a web search with a query   | asks         | runs         | runs         |
/// |   of at most 512 characters                                   |              |              |              |
/// | After untrusted content was read: a fetch whose query and     | asks         | runs         | runs         |
/// |   fragment are at most 256 characters                         |              |              |              |
/// | After untrusted content was read: a longer search query or    | asks         | asks         | runs         |
/// |   fetch query, and anything else that can send data off the   |              |              |              |
/// |   machine (commands with network, MCP), or change what        |              |              |              |
/// |   outlives the session                                        |              |              |              |
/// | Memory kept for every workspace (user scope)                  | asks         | asks         | asks         |
/// | GitHub: a read, or a write whose class the owner's GitHub     | asks         | runs, shown  | runs, shown  |
/// |   table allows for the repository and the model               |              |              |              |
/// | GitHub: a write whose class the table sets to "Ask first"     | asks         | asks         | asks         |
/// | GitHub: blocked, read only, or a class the table sets "Off"   | refused      | refused      | refused      |
/// | GitHub, after untrusted content was read: a write to a        | asks         | asks         | asks         |
/// |   repository other than the chat folder's, or to a public one |              |              |              |
/// |   while the folder's own is private                           |              |              |              |
/// | An MCP tool the owner marked "ask", or of unknown effect      | asks         | asks         | asks         |
/// | Accepting a goal's plan (the user's answer is the acceptance) | asks         | asks         | asks         |
/// | Changing the workspace while a goal is planned                | denied       | denied       | denied       |
/// | Anything that asks, with nobody there to answer               | denied       | denied       | denied       |
/// </code>
/// <para>Not asked in Standard though the brief named them, and why: deleting many files and rewriting git history inside the
/// folder are things a contained command does, and the policy never reads a command's text (SI-03), so it cannot tell them from
/// a build; both stay inside the folder, git keeps rewritten commits in its reflog, and a push needs the network, which the
/// sandbox does not have, so a push always reaches the full-rights question. Writing outside the folder is impossible from the
/// sandbox and so, too, reaches that question.</para>
/// <para>A user rule turns a mode-table question into permission (as before); it never answers the full-rights question.</para>
/// <para>The web rows are the owner's decision of 2026-12-03 ("I also don't want models to be hindered in doing websearch, like
/// what is even the purpose of that"): in Standard neither web tool asks, for any site, visited before or not. One guard stays, a
/// delegated departure from the plan's taint rule F-2: after the session has read untrusted content, a search whose query is longer
/// than <see cref="MaxQuietSearchQuery"/> characters, or a fetch whose URL's query and fragment are longer than
/// <see cref="MaxQuietFetchQuery"/>, asks. That is the shape of sending data off the machine; an ordinary lookup never meets it.</para>
/// </remarks>
public static class AccessLevels
{
    /// <summary>The longest search query Standard sends without asking after untrusted content was read.</summary>
    public const int MaxQuietSearchQuery = 512;

    /// <summary>The longest query and fragment of a fetched URL Standard sends without asking after untrusted content was read.</summary>
    public const int MaxQuietFetchQuery = 256;

    /// <summary>The web search tool, which Standard runs without asking.</summary>
    public const string WebSearchTool = "web_search";

    /// <summary>The web fetch tool, which Standard runs without asking.</summary>
    public const string WebFetchTool = "web_fetch";

    /// <summary>
    /// Whether a web call's payload is longer than Standard sends without asking after untrusted content: a search's
    /// <paramref name="text"/> (its query) over <see cref="MaxQuietSearchQuery"/>, a fetch's (its URL) query and fragment over
    /// <see cref="MaxQuietFetchQuery"/>. A URL that cannot be read counts as long.
    /// </summary>
    public static bool IsLongWebPayload(string tool, string? text)
    {
        if (text is null)
        {
            return false;
        }

        if (string.Equals(tool, WebSearchTool, StringComparison.Ordinal))
        {
            return text.Length > MaxQuietSearchQuery;
        }

        return string.Equals(tool, WebFetchTool, StringComparison.Ordinal)
            && (!Uri.TryCreate(text, UriKind.Absolute, out Uri? url) || url.Query.Length + url.Fragment.Length > MaxQuietFetchQuery);
    }

    /// <summary>
    /// Whether the access level itself, without any rule of the user's, lets a network call reach the origins its arguments name
    /// (2026-12-03): Standard's web search and web fetch, another network tool's site allowed for the session, anything in full access. Such a call needs
    /// no approval and no entry in the policy's egress list for those origins; a call that only a user rule let through still
    /// needs the list, as before. The decision is <see cref="PolicyEngine.Decide"/>'s, made again without the rules.
    /// </summary>
    public static bool OpensOrigins(PolicyState state, ActionFacts facts)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(facts);
        return facts.Effect == ToolEffect.Network && PolicyEngine.Decide(state with { Rules = [] }, facts) is PolicyDecision.Allow;
    }

    /// <summary>Whether <paramref name="tool"/> is one of the two web tools.</summary>
    public static bool IsWebTool(string tool) =>
        string.Equals(tool, WebSearchTool, StringComparison.Ordinal) || string.Equals(tool, WebFetchTool, StringComparison.Ordinal);

    /// <summary>The globs of the protected files (2026-12-03): what the harness and git read to decide what runs.</summary>
    public static IReadOnlyList<string> ProtectedGlobs { get; } = [".ag1s/**", ".git/**"];

    /// <summary>
    /// What the model is told of its level, one line: what runs without asking and what asks the user. Few words, no lecture
    /// (2026-12-03, item 6).
    /// </summary>
    public static string ModelLine(SessionMode mode) => mode switch
    {
        SessionMode.Standard => "standard - edits, sandboxed commands, web search and web fetch run unasked; .git and full rights ask",
        SessionMode.FullAccess => "full access - shell and jobs start as the user's normal non-elevated account for folders the user has granted; keep a granted local path the user names rather than substituting ws:. Only what the user marked to ask asks; UAC is never requested",
        SessionMode.Autonomous => "autonomous - changes to the workspace run without asking the user",
        SessionMode.ReadOnly => "read-only - the workspace cannot be changed; write and edit are denied and commands run without write access",

        // Locked down keeps the words the mode always had, so what its sessions were told does not change.
        _ => "interactive - changes to the workspace ask the user first",
    };

    /// <summary>
    /// Whether a workspace-relative path is a protected file: its first folder is <c>.ag1s</c> or <c>.git</c>, as Windows resolves
    /// the name (any case, trailing dots and spaces dropped, a stream suffix ignored, the 8.3 short names <c>GIT~1</c> and
    /// <c>AG1S~1</c> included).
    /// </summary>
    public static bool IsProtected(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        foreach (string part in path.Replace('\\', '/').Split('/'))
        {
            string name = part.Split(':')[0].TrimEnd('.', ' ');
            if (name.Length == 0)
            {
                continue;
            }

            return name.Equals(".git", StringComparison.OrdinalIgnoreCase) || name.Equals(".ag1s", StringComparison.OrdinalIgnoreCase) || IsShortName(name);
        }

        return false;
    }

    private static bool IsShortName(string name)
    {
        int tilde = name.IndexOf('~', StringComparison.Ordinal);
        if (tilde < 0 || tilde == name.Length - 1 || !name[(tilde + 1)..].All(char.IsAsciiDigit))
        {
            return false;
        }

        string stem = name[..tilde];
        return stem.Equals("GIT", StringComparison.OrdinalIgnoreCase) || stem.Equals("AG1S", StringComparison.OrdinalIgnoreCase);
    }
}
