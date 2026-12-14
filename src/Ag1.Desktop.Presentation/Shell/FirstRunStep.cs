namespace Ag1.Desktop.Presentation.Shell;

/// <summary>What the window does first (<see cref="FirstRun"/>).</summary>
public enum FirstRunStep
{
    /// <summary>Nothing of its own: the window opens as it always does.</summary>
    Nothing,

    /// <summary>No model at all: the calm screen with the two ways to get one.</summary>
    Choices,

    /// <summary>A model a session could use: the start, a greeting and a box, whenever nothing is open (<see cref="ChatStart"/>).</summary>
    Start,
}
