namespace Ag1.Tools.Data;

/// <summary>How a search ended.</summary>
public static class WebSearchStatus
{
    /// <summary>Results were found.</summary>
    public const string Results = "results";

    /// <summary>The engine answered and found nothing.</summary>
    public const string Empty = "empty";

    /// <summary>The engine refused automated searches, asking for a human check; nothing was found or ruled out.</summary>
    public const string Blocked = "blocked";

    /// <summary>No endpoint gave a page that could be read; nothing was found or ruled out.</summary>
    public const string Unavailable = "unavailable";
}
