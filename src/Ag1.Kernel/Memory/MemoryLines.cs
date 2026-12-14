namespace Ag1.Kernel.Memory;

/// <summary>The tail's lines of memory.</summary>
/// <param name="Workspace">The lines of <c>&lt;memory&gt;</c>.</param>
/// <param name="Owner">The lines of <c>&lt;owner_preferences&gt;</c>, its lead first; none when nothing is kept about the owner.</param>
internal sealed record MemoryLines(IReadOnlyList<string> Workspace, IReadOnlyList<string> Owner);
