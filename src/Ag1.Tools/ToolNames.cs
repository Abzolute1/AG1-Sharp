namespace Ag1.Tools;

/// <summary>The names of the tools of design spec P3.4 contract 8 and of P4.4 contract 2.</summary>
public static class ToolNames
{
    /// <summary>Read a text file.</summary>
    public const string Read = "read";

    /// <summary>List a directory.</summary>
    public const string Ls = "ls";

    /// <summary>Searches the web (plan revision 76, C21).</summary>
    public const string WebSearch = "web_search";

    /// <summary>Reads a web page (plan revision 76, C21).</summary>
    public const string WebFetch = "web_fetch";

    /// <summary>Downloads one public raster image into the workspace through the Host's egress channel.</summary>
    public const string WebDownload = "web_download";

    /// <summary>Finds the approved tools of the registered MCP servers (plan revision 112, C11).</summary>
    public const string McpSearch = "mcp_search";

    /// <summary>Calls one approved MCP tool (plan revision 112, C11).</summary>
    public const string McpCall = "mcp_call";

    /// <summary>GitHub's REST API (P7.4 contract 8; plan revision 114, C13).</summary>
    public const string GitHub = "github";

    /// <summary>The page a model built, in the desktop's preview (design spec P9.0, plan revision 167): a Kernel tool.</summary>
    public const string Preview = "preview";

    /// <summary>A mockup the model drew, shown beside the conversation on the session's mockup board (2026-12-10): a Kernel tool.</summary>
    public const string Mockup = "mockup";

    /// <summary>The tool host's internal git half of <c>github</c>'s fetch, pull and clone (GitHub stage 2), whose receipt is said as <c>github</c>'s are.</summary>
    public const string GitWire = "gitwire";

    /// <summary>Search file contents.</summary>
    public const string Grep = "grep";

    /// <summary>Find files by name.</summary>
    public const string Find = "find";

    /// <summary>Create or replace a file.</summary>
    public const string Write = "write";

    /// <summary>Replace text in a file.</summary>
    public const string Edit = "edit";

    /// <summary>Run a command.</summary>
    public const string Shell = "shell";

    /// <summary>Keep the session's typed task state (P4.4 contract 2): a Kernel tool.</summary>
    public const string TaskState = "task_state";

    /// <summary>Keep the session's todo list (P4.4 contract 2): a Kernel tool.</summary>
    public const string Todo = "todo";

    /// <summary>Submit a goal's plan for the user's answer (P4.4 contract 16): a Kernel tool that always asks.</summary>
    public const string SubmitPlan = "submit_plan";

    /// <summary>Ask for a goal's completion transaction (P4.4 contract 10): a Kernel tool.</summary>
    public const string Complete = "complete";

    /// <summary>Reads the workspace's git repository with every feature that runs code or reaches the network off (plan revision 49, E1).</summary>
    public const string Repo = "repo";

    /// <summary>The internal restore of an undo (plan revision 50, U3): never in the model's catalog.</summary>
    public const string Restore = "restore";

    /// <summary>The background jobs (plan revision 51, J1).</summary>
    public const string Job = "job";

    /// <summary>The subagents (plan revision 52, T1).</summary>
    public const string Task = "task";

    /// <summary>A summary of the conversation, asked for only when the harness compacts the context (plan revision 48, C7).</summary>
    public const string SubmitSummary = "submit_summary";

    /// <summary>The Kernel tool over the session's stored artifacts and their leases (P4.4 contract 6).</summary>
    public const string Artifact = "artifact";

    /// <summary>The Kernel tool over the two memory documents (P4.4 contract 4).</summary>
    public const string Memory = "memory";

    /// <summary>The Kernel tool that brackets work into episodes and finds them again (P4.4 contract 5).</summary>
    public const string Episode = "episode";

    /// <summary>The tool host tool that reads a capsule of file excerpts (P4.4 contract 7).</summary>
    public const string SourceContext = "source_context";

    /// <summary>The tool host's internal tool that finds verifier markers at the workspace root (P4.4 contract 8).</summary>
    public const string Detect = "detect";

    /// <summary>The tool that runs a verifier and records its receipt (P4.4 contract 8).</summary>
    public const string Check = "check";

    /// <summary>
    /// The independent review's closing tool (2026-12-10): offered only to the reviewer of a <c>check</c> of kind review, never in the
    /// default catalog, so no session's head carries it.
    /// </summary>
    public const string Verdict = "verdict";

    /// <summary>
    /// Hash workspace files for the check of a task state's <c>file:</c> references (plan revision 36): internal to the
    /// tool host, never in the model's catalog, reached only through the dry run of a <c>task_state</c> call.
    /// </summary>
    public const string Digest = "digest";

    /// <summary>
    /// A file's identity for the repetition guard (plan revision 47, R10): internal to the tool host, never in the
    /// model's catalog, run by the harness before a call with a target is proposed.
    /// </summary>
    public const string Identity = "identity";
}
