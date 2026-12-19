namespace Ag1.Domain.Tools;

/// <summary>How one tool execution ended in the tool host (design spec §7.5).</summary>
public enum ToolStatus
{
    /// <summary>Never a status; the value of an unset field.</summary>
    None = 0,

    /// <summary>The tool ran to its end. For a command this says nothing about its exit code.</summary>
    Succeeded,

    /// <summary>The tool could not do what was asked; the receipt names the error.</summary>
    Failed,

    /// <summary>The Host withdrew the call and the tool stopped.</summary>
    Cancelled,

    /// <summary>The tool ran longer than it was allowed and was stopped.</summary>
    TimedOut,

    /// <summary>The tool exceeded the output limit, including bytes buffered at exit.</summary>
    OutputLimit,
}
