namespace Ag1.Tools;

/// <summary>The defaults and bounds of the tools (design spec P3.4 contract 8, §7.1 CO-5).</summary>
public static class ToolLimits
{
    /// <summary>Lines <c>read</c> returns when the call does not say.</summary>
    public const int ReadLines = 2_000;

    /// <summary>The most characters of a web page's text one <c>web_fetch</c> returns (plan revision 76, C21).</summary>
    public const int WebPageChars = 12_000;

    /// <summary>Levels <c>ls</c> descends when the call does not say.</summary>
    public const int LsDepth = 1;

    /// <summary>The deepest <c>ls</c> descends.</summary>
    public const int LsMaxDepth = 3;

    /// <summary>Matches <c>grep</c> returns when the call does not say.</summary>
    public const int GrepMatches = 100;

    /// <summary>The most matches <c>grep</c> returns.</summary>
    public const int GrepMaxMatches = 500;

    /// <summary>The most lines of context <c>grep</c> shows before and after a match (audit T12).</summary>
    public const int GrepMaxContext = 10;

    /// <summary>The most entries of one folder the tools read; of a larger folder the first ones are read and the result says so (design spec §7.7 PA-8, audit T15).</summary>
    public const int MaxListEntries = 10_000;

    /// <summary>Paths <c>find</c> returns when the call does not say.</summary>
    public const int FindResults = 200;

    /// <summary>The most paths <c>find</c> returns.</summary>
    public const int FindMaxResults = 1_000;

    /// <summary>How long a tool may run when the call does not say: 120 s.</summary>
    public const int TimeoutMs = 120_000;

    /// <summary>The longest a call may ask for: 600 s.</summary>
    public const int MaxTimeoutMs = 600_000;

    /// <summary>The result budget of <c>read</c> and <c>edit</c>: 56 KiB.</summary>
    public const int LargeResultBytes = 56 * 1024;

    /// <summary>The result budget of <c>write</c>: 8 KiB.</summary>
    public const int SmallResultBytes = 8 * 1024;

    /// <summary>The result budget of every other tool: 24 KiB.</summary>
    public const int ResultBytes = 24 * 1024;

    /// <summary>How long a background job may run before the tool host stops it: 24 hours (contract 15; plan revision 51, J1).</summary>
    public const int JobLifetimeMs = 24 * 60 * 60 * 1000;

    /// <summary>How much of the end of a command's output its receipt keeps: 64 KiB.</summary>
    public const int ShellTailBytes = 64 * 1024;

    /// <summary>
    /// The most output one command may produce before it is stopped: 8 MiB. This returns control promptly when a
    /// broken command repeats an error, while still leaving ample room for useful build and diagnostic output.
    /// </summary>
    public const long ShellOutputLimitBytes = Domain.Tools.ToolOutputChunk.MaxCommandBytes;
}
