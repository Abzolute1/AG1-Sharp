namespace Ag1.Desktop.Presentation.Design;

/// <summary>How wide the conversation and the message box may grow in a large window (Settings → Appearance, 2026-12-03).</summary>
public enum ConversationWidth
{
    /// <summary>640 px.</summary>
    Narrow,

    /// <summary>760 px, the design's reading column.</summary>
    Standard,

    /// <summary>920 px.</summary>
    Wide,

    /// <summary>As wide as the window allows.</summary>
    Full,
}
