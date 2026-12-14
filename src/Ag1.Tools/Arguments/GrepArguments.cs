namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>grep</c>.</summary>
public sealed record GrepArguments(
    string Pattern,
    string? Path = null,
    string? Glob = null,
    bool? IgnoreCase = null,
    int? MaxMatches = null,
    int? Context = null,
    string? Output = null,
    bool? IncludeIgnored = null);
