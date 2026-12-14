namespace Ag1.Domain.Preview;

/// <summary>The actions of the <c>preview</c> tool (design spec P9.0, plan revision 167).</summary>
public static class PreviewActions
{
    /// <summary>Opens a file of the session's folder, served read-only on a loopback port, or the loopback address of a job of the session.</summary>
    public const string Open = "open";

    /// <summary>Loads the page again.</summary>
    public const string Reload = "reload";

    /// <summary>The page's visible text, with plain facts about each canvas.</summary>
    public const string Text = "text";

    /// <summary>The page's accessibility tree, bounded.</summary>
    public const string Tree = "tree";

    /// <summary>The console's messages and the page's uncaught errors since the last read or load.</summary>
    public const string Console = "console";

    /// <summary>The page's network requests and their results since the last read or load.</summary>
    public const string Requests = "requests";

    /// <summary>Runs a short script in the page and reads back its result as JSON.</summary>
    public const string Script = "script";

    /// <summary>
    /// A picture of what the page or one frame of a board draws, for a model that sees (plan revision 183, row D-P8-106): a page's visible
    /// part, or all of it; a frame at its own size.
    /// </summary>
    public const string Picture = "picture";

    /// <summary>Every action, in the order the tool's schema lists them.</summary>
    public static IReadOnlyList<string> All { get; } = [Open, Reload, Text, Tree, Console, Requests, Script, Picture];

    /// <summary>The longest a target may be, in characters.</summary>
    public const int MaxTarget = 2_048;

    /// <summary>The longest a script may be, in characters.</summary>
    public const int MaxCode = 16_384;

    /// <summary>The actions that take a frame of a board (P9.0b, plan revision 177).</summary>
    public static IReadOnlyList<string> OnFrame { get; } = [Text, Tree, Console, Script, Picture];

    /// <summary>The longest a frame's name may be, in characters.</summary>
    public const int MaxFrame = 512;

    /// <summary>
    /// What the pane is asked for a call of the <c>mockup</c> tool (2026-12-10): show the session's mockup board, on the mockup just stored.
    /// Not an action of <c>preview</c>, and so not in <see cref="All"/>.
    /// </summary>
    public const string Mockup = "mockup";

    /// <summary>
    /// The target of <c>open</c> that shows the session's mockup board, where a frame is named by the mockup's name (2026-12-10). No file
    /// of a folder can be called this, since a colon is no part of a Windows file name.
    /// </summary>
    public const string MockupsTarget = "mockup:";
}
