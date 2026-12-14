namespace Ag1.Desktop.Presentation.Text;

/// <summary>A piece of a drawing's text in one style: plain characters only, never markup.</summary>
/// <param name="Text">Its characters, white space collapsed as SVG collapses it.</param>
/// <param name="Dx">How far it moves across before it starts, in the drawing's units.</param>
/// <param name="Dy">How far it moves down before it starts, in the drawing's units; it stays moved for the runs after it.</param>
/// <param name="FontSize">Its font size, in the drawing's units.</param>
/// <param name="Weight">Its weight, from 1 to 1000: 400 is normal, 700 bold.</param>
/// <param name="Italic">Whether it is italic.</param>
/// <param name="Font">The kind of font it is drawn in.</param>
/// <param name="Color">Its colour as 0xAARRGGBB, its opacity and its groups' opacity in the alpha; 0 alpha takes its place unseen.</param>
/// <param name="Baseline">Which of its lines sits on its y position.</param>
public sealed record SvgTextRun(string Text, double Dx, double Dy, double FontSize, int Weight, bool Italic, SvgFontKind Font, uint Color, SvgTextBaseline Baseline)
{
    /// <summary>Whether it can be seen: some alpha in its colour.</summary>
    public bool Seen => Color >> 24 != 0;
}
