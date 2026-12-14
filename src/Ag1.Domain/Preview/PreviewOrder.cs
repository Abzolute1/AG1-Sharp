namespace Ag1.Domain.Preview;

/// <summary>
/// One action of the <c>preview</c> tool, as the Kernel asks it of the desktop's preview pane (design spec P9.0, plan revision 167).
/// </summary>
/// <param name="Action">One of <see cref="PreviewActions.All"/>.</param>
/// <param name="Target">
/// For <c>open</c>: a file of the session's folder, relative to it, a folder of mockups to open as a board, or the loopback address of a
/// job of the session; null for the others.
/// </param>
/// <param name="Code">For <c>script</c>: the JavaScript to run in the page; null for the others.</param>
/// <param name="Frame">
/// For <c>text</c>, <c>tree</c>, <c>console</c> and <c>script</c> while a board is open: the mockup's file whose frame they act on (P9.0b,
/// plan revision 177); null for the board or a page.
/// </param>
/// <param name="Full">For <c>picture</c> of a page: the whole page rather than the part in view (plan revision 183).</param>
public sealed record PreviewOrder(string Action, string? Target = null, string? Code = null, string? Frame = null, bool Full = false);
