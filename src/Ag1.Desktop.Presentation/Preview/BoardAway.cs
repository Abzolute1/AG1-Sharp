namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// A mockup's frame tried to go to another site and the board's own policy stopped it before the browser asked the desktop (plan revision
/// 177, row D-P8-101): the console and the model are told, as for a page. The board says only what its policy refused.
/// </summary>
/// <param name="Address">The address the frame tried to open, an http or https address.</param>
public sealed record BoardAway(string Address) : BoardMessage;
