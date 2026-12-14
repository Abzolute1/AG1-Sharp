namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>ls</c>.</summary>
public sealed record LsArguments(string? Path = null, int? Depth = null);
