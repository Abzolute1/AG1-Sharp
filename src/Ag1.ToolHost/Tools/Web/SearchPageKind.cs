namespace Ag1.ToolHost.Tools.Web;

/// <summary>What a page of DuckDuckGo's said.</summary>
internal enum SearchPageKind
{
    /// <summary>It listed results.</summary>
    Results,

    /// <summary>It said there were none.</summary>
    Empty,

    /// <summary>It asked for a human check instead of answering. Such a page is never answered.</summary>
    Blocked,

    /// <summary>It was none of these, so nothing can be read from it.</summary>
    Unreadable,
}
