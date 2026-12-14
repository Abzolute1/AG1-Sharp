namespace Ag1.Domain.Preview;

/// <summary>
/// One call of the <c>mockup</c> tool (the owner's request of 2026-12-10): a mockup the model drew, stored by the Host for the session as a
/// new version of <paramref name="Name"/> and shown on the session's mockup board in the desktop's preview.
/// </summary>
/// <param name="Name">The mockup's identity, such as <c>home</c> or <c>pricing-b</c> (<see cref="MockupLimits.IsName"/>).</param>
/// <param name="Html">An HTML fragment, a complete HTML document, or an SVG document, as the model wrote it.</param>
/// <param name="Title">A title for the frame's label; null for none.</param>
/// <param name="Width">The frame's width in CSS pixels; null to take the mockup's own or the default.</param>
/// <param name="Height">The frame's height in CSS pixels; null to take the mockup's own, or to measure a fragment's content.</param>
public sealed record MockupOrder(string Name, string Html, string? Title = null, int? Width = null, int? Height = null);
