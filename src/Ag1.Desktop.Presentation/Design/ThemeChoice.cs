namespace Ag1.Desktop.Presentation.Design;

/// <summary>The themes the user may choose (contract 9): Graphite by default, Tokyo, Light, or follow Windows.</summary>
public enum ThemeChoice
{
    /// <summary>Graphite, the dark default.</summary>
    Graphite,

    /// <summary>Tokyo.</summary>
    Tokyo,

    /// <summary>Light.</summary>
    Light,

    /// <summary>Follow Windows: Graphite when Windows is dark, Light when it is light.</summary>
    System,
}
