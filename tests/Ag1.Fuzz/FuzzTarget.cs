namespace Ag1.Fuzz;

/// <summary>One fuzz target: its corpus directory's name, its code, and the one exception it may throw, if any.</summary>
public sealed record FuzzTarget(string Name, Func<ReadOnlyMemory<byte>, Task> Run, Type? Declared);
