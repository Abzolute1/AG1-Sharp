using Ag1.Contracts.Events;

namespace Ag1.Kernel.Sessions;

/// <summary>One active task note.</summary>
/// <param name="Kind">What kind of note it is.</param>
/// <param name="Statement">What it says, the model's.</param>
public sealed record NoteView(TaskEntryKind Kind, string Statement);
