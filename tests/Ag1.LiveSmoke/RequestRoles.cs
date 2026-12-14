namespace Ag1.LiveSmoke;

/// <summary>
/// Whose model request one is, read from the tools its body offers (the egress has nothing else that tells them apart): a session's
/// own request offers the whole catalog, <c>task</c> among it; an <c>explore</c> subagent's offers <c>read</c> and a few more but never
/// <c>task</c> (<c>src/Ag1.Kernel/Subagents/ChildCatalog.cs</c>); a compaction's offers <c>submit_summary</c> alone
/// (<c>src/Ag1.Kernel/Context/Compaction/Compactor.cs</c>).
/// </summary>
internal static class RequestRoles
{
    /// <summary>A session's own request.</summary>
    public const string Main = "main";

    /// <summary>A subagent's request.</summary>
    public const string Child = "child";

    /// <summary>A compaction's summary request.</summary>
    public const string Summary = "summary";

    /// <summary>The role of a request offering <paramref name="tools"/>.</summary>
    public static string Of(IReadOnlyList<string> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        if (tools is ["submit_summary"])
        {
            return Summary;
        }

        return tools.Count > 0 && !tools.Contains("task", StringComparer.Ordinal) && tools.Contains("read", StringComparer.Ordinal) ? Child : Main;
    }
}
