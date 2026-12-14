namespace Ag1.Desktop.Presentation.Preview;

/// <summary>The owner pressed Ask for changes on a frame's label of the session's board of mockups (2026-12-10).</summary>
/// <param name="File">The frame's file, the mockup's name with <c>.html</c>.</param>
/// <param name="Version">The version the frame shows.</param>
public sealed record BoardAsk(string File, int Version) : BoardMessage;
