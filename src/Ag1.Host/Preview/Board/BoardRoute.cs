namespace Ag1.Host.Preview.Board;

/// <summary>What one of the harness's own addresses asks for.</summary>
internal enum BoardRoute
{
    /// <summary>A reserved address that names nothing: 404.</summary>
    None,

    /// <summary>The board's page for a folder: <c>/.ag1s/board/FOLDER/</c>.</summary>
    Page,

    /// <summary>The board's script: <c>/.ag1s/board.js</c>.</summary>
    Script,

    /// <summary>The board's style: <c>/.ag1s/board.css</c>.</summary>
    Style,

    /// <summary>The board's icon, so that the browser asks for no other: <c>/.ag1s/board.svg</c>.</summary>
    Icon,

    /// <summary>A folder's mockups and where they lie: <c>/.ag1s/list/FOLDER/</c>, with <c>?after=VERSION</c> to wait for a change.</summary>
    List,

    /// <summary>A file of the folder shown read-only as text, for the session panel's Outputs (row D-P8-118): <c>/.ag1s/text/PATH</c>.</summary>
    Text,

    /// <summary>The board of a session's mockups (the mockup tool, 2026-12-10): <c>/.ag1s/mockups/SESSION/</c>.</summary>
    MockupPage,

    /// <summary>A session's mockups and where they lie: <c>/.ag1s/mockups/SESSION/list</c>, with <c>?after=VERSION</c> to wait for a save.</summary>
    MockupList,

    /// <summary>One mockup's document: <c>/.ag1s/mockups/SESSION/NAME.html</c>, its latest version, or with <c>?v=N</c> its version N.</summary>
    MockupDocument,
}
