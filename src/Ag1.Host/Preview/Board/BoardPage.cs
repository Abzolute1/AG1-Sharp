using System.Collections.Frozen;

namespace Ag1.Host.Preview.Board;

/// <summary>
/// The mockup board's own page, script and style (design spec P9.0b, plan revision 177): plain HTML, CSS and JavaScript embedded in the
/// Host, the harness's and never the model's, served under a policy of their own that lets the page run only its own script and style,
/// load nothing from anywhere else, frame only the folder's own files, and be framed by nothing.
/// </summary>
internal static class BoardPage
{
    /// <summary>The board's page rules: its own script and style alone, its own server alone, frames of the folder alone, framed by nothing.</summary>
    public const string Policy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; frame-src 'self'; connect-src 'self'; "
        + "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    private static readonly FrozenDictionary<BoardRoute, (string Name, string Type)> Resources = new Dictionary<BoardRoute, (string, string)>
    {
        [BoardRoute.Page] = ("board.html", "text/html; charset=utf-8"),
        [BoardRoute.Script] = ("board.js", "text/javascript; charset=utf-8"),
        [BoardRoute.Style] = ("board.css", "text/css; charset=utf-8"),
        [BoardRoute.Icon] = ("board.svg", "image/svg+xml"),
    }.ToFrozenDictionary();

    private static readonly Lazy<FrozenDictionary<BoardRoute, byte[]>> Bytes = new(Read);

    /// <summary>The page, script or style of <paramref name="route"/>.</summary>
    public static FileReply Answer(BoardRoute route) =>
        Resources.TryGetValue(route, out (string Name, string Type) resource)
            ? FileReply.Bytes(Bytes.Value[route], resource.Type, Policy)
            : FileReply.Status(404, "Not Found");

    private static FrozenDictionary<BoardRoute, byte[]> Read() => Resources.ToFrozenDictionary(static pair => pair.Key, static pair =>
    {
        using Stream stream = typeof(BoardPage).Assembly.GetManifestResourceStream("Ag1.Host.Board." + pair.Value.Name)
            ?? throw new InvalidOperationException("The board's " + pair.Value.Name + " is not in the Host.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    });
}
