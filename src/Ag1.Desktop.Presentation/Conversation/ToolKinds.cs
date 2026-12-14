namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// What kind of step a tool call is, for counting and saying it (the live line and the group's line of 2026-12-04): reads, edits and
/// commands, added and updated to-dos, and one kind for each tool the model has. A kind the desktop does not know is
/// <see cref="Other"/>; every tool of the catalog has its own (a test holds it).
/// </summary>
internal static class ToolKinds
{
    public const string Read = "read";
    public const string Write = "write";
    public const string Edit = "edit";
    public const string Run = "run";
    public const string Job = "job";
    public const string Search = "search";
    public const string List = "list";
    public const string Web = "web";
    public const string Page = "page";
    public const string Download = "download";
    public const string Agent = "agent";
    public const string TodoAdd = "todo-add";
    public const string TodoUpdate = "todo-update";
    public const string TodoList = "todo-list";
    public const string Todo = "todo";
    public const string Notes = "notes";
    public const string Memory = "memory";
    public const string Episode = "episode";
    public const string Plan = "plan";
    public const string Goal = "goal";
    public const string Summary = "summary";
    public const string Repo = "repo";
    public const string Check = "check";
    public const string Connected = "connected";
    public const string ConnectedSearch = "connected-search";
    public const string GitHub = "github";
    public const string Preview = "preview";
    public const string Mockup = "mockup";
    public const string Other = "other";

    /// <summary>The kind of a call of <paramref name="tool"/> with <paramref name="arguments"/> (empty while only its name is known).</summary>
    public static string Of(string tool, string arguments) => tool switch
    {
        "read" or "source_context" or "artifact" => Read,
        "write" => Write,
        "edit" or "restore" => Edit,
        "shell" => Run,
        "job" => Job,
        "check" or "detect" => Check,
        "grep" or "find" => Search,
        "ls" => List,
        "web_search" => Web,
        "web_fetch" => Page,
        "web_download" => Download,
        "task" => Agent,
        "todo" => WorkWords.Argument(arguments, "op") switch
        {
            "add" => TodoAdd,
            "update" => TodoUpdate,
            "list" => TodoList,
            _ => Todo,
        },
        "task_state" => Notes,
        "memory" => Memory,
        "episode" => Episode,
        "submit_plan" => Plan,
        "complete" => Goal,
        "submit_summary" => Summary,
        "repo" => Repo,
        "mcp_search" => ConnectedSearch,
        "mcp_call" => Connected,
        "github" => GitHub,
        "preview" => Preview,
        "mockup" => Mockup,
        _ => Other,
    };

    /// <summary>How many to-dos a call of kind <see cref="TodoAdd"/> adds: the length of its list, else one.</summary>
    public static int Items(string arguments) => WorkWords.Count(arguments, "items") is > 0 and var count ? count : 1;
}
