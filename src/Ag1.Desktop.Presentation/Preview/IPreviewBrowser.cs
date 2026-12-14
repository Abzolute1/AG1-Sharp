namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The pane's browser as the preview desk drives it (design spec P9.0, plan revision 167): the WinUI view over WebView2, or a fake in the
/// tests. Every member is called on the UI thread. What the page logs, loads and is refused, the browser tells <see cref="PreviewPage"/>.
/// </summary>
public interface IPreviewBrowser
{
    /// <summary>Shows the pane and loads <paramref name="address"/>; null once the page has loaded, or the words of why it did not.</summary>
    Task<string?> LoadAsync(Uri address, CancellationToken cancellationToken);

    /// <summary>Loads the page shown again; null once it has loaded, or the words of why it did not.</summary>
    Task<string?> ReloadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Evaluates <paramref name="expression"/> in the page's main frame, its promise awaited and its value returned by value, without a user
    /// gesture: the answer of the DevTools protocol's <c>Runtime.evaluate</c>, as JSON.
    /// </summary>
    Task<string> EvaluateAsync(string expression, CancellationToken cancellationToken);

    /// <summary>
    /// Evaluates <paramref name="expression"/> as <see cref="EvaluateAsync"/> does, in the newest document of a frame of the board whose
    /// address <paramref name="matches"/> (plan revision 177); null when no such document is loaded.
    /// </summary>
    Task<string?> EvaluateInFrameAsync(string expression, Func<string, bool> matches, CancellationToken cancellationToken);

    /// <summary>
    /// Calls <paramref name="method"/> of the DevTools protocol on the page's top document with <paramref name="parameters"/>, as JSON, and
    /// returns its answer: how the pictures are taken (plan revision 183).
    /// </summary>
    Task<string> DevToolsAsync(string method, string parameters, CancellationToken cancellationToken);

    /// <summary>Sends <paramref name="json"/> to the board's page, which reads it as one of the shapes it knows.</summary>
    void Post(string json);

    /// <summary>
    /// Lets the page go without hiding the pane (2026-12-12): its scripts stop and it draws nothing until a page is loaded again. For a page
    /// nobody can see whose chat has no turn running.
    /// </summary>
    void Unload();
}
