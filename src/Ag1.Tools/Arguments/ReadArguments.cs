namespace Ag1.Tools.Arguments;

/// <summary>The arguments of <c>read</c>.</summary>
public sealed record ReadArguments(string Path, int? Offset = null, int? Limit = null);
