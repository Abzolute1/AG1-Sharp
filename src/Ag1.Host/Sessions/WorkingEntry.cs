namespace Ag1.Host.Sessions;

/// <summary>One working-memory setting as <c>context-memory.json</c> holds it (context pass 2B).</summary>
/// <param name="Mode"><c>auto</c>, <c>lean</c>, <c>balanced</c>, <c>roomy</c> or <c>fixed</c>.</param>
/// <param name="Ceiling">For <c>fixed</c>: the ceiling in tokens.</param>
internal sealed record WorkingEntry(string Mode, int? Ceiling = null);
