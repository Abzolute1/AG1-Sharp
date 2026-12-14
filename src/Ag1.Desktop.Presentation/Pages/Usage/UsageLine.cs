using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One line of a usage table (Models → Usage and cost): a model or a session, or within a session its own requests and each subagent's;
/// its requests and tokens (fresh input, cache read, cache write, output and the reasoning within it) short in tabular figures, exact
/// for the screen reader; and its cost in <see cref="UsageFigures"/>' words.
/// </summary>
/// <param name="Name">What it is: "Opus 5.5", "Fix the login page", "Its own requests".</param>
/// <param name="Detail">The quiet line under it: the provider, or "2 subagents"; empty for none.</param>
/// <param name="Total">What its requests used and cost.</param>
/// <param name="AutomationId">The automation id of its row.</param>
/// <param name="IsPart">Whether it is a part of the session above it, drawn indented.</param>
/// <param name="Id">The model's id at its provider, for the row's tooltip; empty for a session.</param>
public sealed record UsageLine(string Name, string Detail, UsageTotalBody Total, string AutomationId, bool IsPart = false, string Id = "")
{
    /// <summary>The row's tooltip: the model's raw id, or the name when it has none.</summary>
    public string Tip => Id.Length > 0 ? Id : Name;

    /// <summary>"12".</summary>
    public string Requests => UsageFigures.Count(Total.Requests);

    /// <summary>Input neither read from nor written to a cache, short.</summary>
    public string FreshInput => UsageFigures.Tokens(Total.FreshInput);

    /// <summary>Input read from a cache, short.</summary>
    public string CacheRead => UsageFigures.Tokens(Total.CacheRead);

    /// <summary>Input written to a cache, short.</summary>
    public string CacheWrite => UsageFigures.Tokens(Total.CacheWrite);

    /// <summary>Output, reasoning included, short.</summary>
    public string Output => UsageFigures.Tokens(Total.Output);

    /// <summary>The reasoning within the output, short.</summary>
    public string Reasoning => UsageFigures.Tokens(Total.Reasoning);

    /// <summary>"$4.21", "at most $4.21", "No price", "Free".</summary>
    public string Cost => UsageFigures.Cost(Total);

    /// <summary>"3 requests with no price"; empty when nothing is left out.</summary>
    public string CostNote => UsageFigures.CostNote(Total);

    /// <summary>What a screen reader says of it, every figure exact.</summary>
    public string AccessibleName => string.Join(
        ", ",
        new[]
        {
            Name,
            Detail,
            UsageFigures.Count(Total.Requests) + (Total.Requests == 1 ? " request" : " requests"),
            UsageFigures.Count(Total.FreshInput) + " fresh input tokens",
            UsageFigures.Count(Total.CacheRead) + " read from the cache",
            UsageFigures.Count(Total.CacheWrite) + " written to the cache",
            UsageFigures.Count(Total.Output) + " output tokens, " + UsageFigures.Count(Total.Reasoning) + " of them reasoning",
            UsageFigures.CostSpoken(Total),
        }.Where(static part => part.Length > 0));
}
