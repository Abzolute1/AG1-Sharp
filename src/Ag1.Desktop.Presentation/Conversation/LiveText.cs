namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>What the running line says: where its words come from, the words, and a count or size that goes with them.</summary>
/// <param name="Source">The kind of event the words come from.</param>
/// <param name="Head">The words: "Writing index.html".</param>
/// <param name="Detail">A count or size: "48 KB"; empty when none.</param>
internal readonly record struct LiveText(LiveSource Source, string Head, string Detail);
