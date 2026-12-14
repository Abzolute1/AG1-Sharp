namespace Ag1.Desktop.Presentation.Shell;

/// <summary>What the model menu offers of a model's thinking (v11, stage D).</summary>
public enum ReasoningKind
{
    /// <summary>Nothing to choose: the menu shows no Effort row.</summary>
    None = 0,

    /// <summary>Named levels: the Effort row opens the slider, one stop per level.</summary>
    Levels,

    /// <summary>A plain on and off: the menu shows a switch row instead.</summary>
    Toggle,
}
