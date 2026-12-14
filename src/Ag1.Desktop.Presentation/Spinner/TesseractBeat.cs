namespace Ag1.Desktop.Presentation.Spinner;

/// <summary>One beat of the spinner's score (<c>build/icon/tesseract/preview.html</c>): a quarter turn, a rest, or the 4D fold.</summary>
public enum TesseractBeat
{
    /// <summary>A stiff quarter turn of the whole figure about one of the cube's three axes.</summary>
    Turn,

    /// <summary>A rest on the icon's pose.</summary>
    Hold,

    /// <summary>A quarter turn in the plane of z and w: the far cell comes forward and the near cell goes back.</summary>
    Fold,
}
