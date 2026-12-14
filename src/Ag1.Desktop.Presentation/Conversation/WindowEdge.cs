namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>The edge of the reasoning window whose line shows under a fade (<see cref="ThinkingWindow.FadedEdge"/>).</summary>
public enum WindowEdge
{
    /// <summary>The oldest line shown, above the newest five.</summary>
    Top,

    /// <summary>The newest line shown, under the five before it.</summary>
    Bottom,
}
