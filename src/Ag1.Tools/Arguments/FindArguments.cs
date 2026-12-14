namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>find</c>.</summary>
public sealed record FindArguments(string Glob, string? Path = null, int? MaxResults = null, bool? IncludeIgnored = null);
